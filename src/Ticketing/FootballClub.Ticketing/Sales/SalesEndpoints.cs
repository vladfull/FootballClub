using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Ticketing.Venue;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace FootballClub.Ticketing.Sales;

/// <summary>Тіло створення утримання.</summary>
/// <param name="SaleEventId">Подія продажу.</param>
/// <param name="SeatIds">Місця.</param>
public sealed record CreateHoldRequest(Guid SaleEventId, List<Guid>? SeatIds);

/// <summary>Тіло створення замовлення.</summary>
/// <param name="HoldId">Утримання, з якого створюється замовлення.</param>
public sealed record CreateOrderRequest(Guid HoldId);

/// <summary>Відповідь на вхід у чергу.</summary>
/// <param name="QueueToken">Токен черги.</param>
/// <param name="Position">Позиція (з 1).</param>
public sealed record QueueJoinResponse(string QueueToken, int Position);

/// <summary>Стан черги у відповіді опитування.</summary>
/// <param name="SaleEventId">Подія.</param>
/// <param name="Position">Позиція.</param>
/// <param name="Admitted">Чи допущений.</param>
/// <param name="AdmissionToken">Токен допуску.</param>
public sealed record QueueStateResponse(Guid SaleEventId, int Position, bool Admitted, string? AdmissionToken);

/// <summary>Квиток у кабінеті вболівальника.</summary>
/// <param name="Id">Квиток.</param>
/// <param name="OrderId">Замовлення.</param>
/// <param name="SaleEventId">Подія продажу.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="Competition">Змагання.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Час початку.</param>
/// <param name="SectorCode">Сектор.</param>
/// <param name="Row">Ряд.</param>
/// <param name="Number">Місце.</param>
/// <param name="Price">Ціна.</param>
/// <param name="Status">Статус квитка.</param>
/// <param name="SaleEventStatus">Статус події продажу (Postponed/Cancelled тощо).</param>
/// <param name="PostponedTo">Нова дата матчу.</param>
/// <param name="DecisionDeadline">Кінцевий строк рішення.</param>
public sealed record TicketDto(Guid Id, Guid? OrderId, Guid SaleEventId, Guid MatchId, string Competition, string Opponent, DateTimeOffset KickoffAt,
    string SectorCode, int Row, int Number, decimal Price, TicketStatus Status, SaleEventStatus SaleEventStatus, DateTimeOffset? PostponedTo, DateTimeOffset? DecisionDeadline);

/// <summary>Замовлення в кабінеті вболівальника.</summary>
/// <param name="Id">Замовлення.</param>
/// <param name="SaleEventId">Подія продажу.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Час початку.</param>
/// <param name="Status">Статус.</param>
/// <param name="Total">Сума.</param>
/// <param name="CreatedAt">Створено.</param>
/// <param name="ExpiresAt">Строк оплати.</param>
/// <param name="PaymentUrl">Посилання на оплату (для очікуючих).</param>
/// <param name="Seats">Кількість місць.</param>
/// <param name="SeasonTicketProductId">Продукт абонемента, якщо це замовлення абонемента.</param>
public sealed record MyOrderDto(Guid Id, Guid? SaleEventId, string? Opponent, DateTimeOffset? KickoffAt, OrderStatus Status, decimal Total,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, string? PaymentUrl, int Seats, Guid? SeasonTicketProductId);

/// <summary>Профіль вболівальника.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Email">Пошта.</param>
/// <param name="DisplayName">Ім'я.</param>
/// <param name="Language">Мова листів.</param>
/// <param name="Phone">Телефон для SMS.</param>
/// <param name="MarketingConsent">Згода на маркетингові розсилки.</param>
/// <param name="ConsentChangedAt">Коли згоду востаннє змінено.</param>
public sealed record ProfileDto(Guid Id, string? Email, string? DisplayName, string Language, string? Phone, bool MarketingConsent = false, DateTimeOffset? ConsentChangedAt = null);

/// <summary>Тіло зміни профілю.</summary>
/// <param name="Language">Мова: <c>uk</c> або <c>en</c>.</param>
/// <param name="Phone">Телефон (порожній рядок — прибрати).</param>
/// <param name="MarketingConsent">Згода на маркетингові повідомлення (фіксується час зміни).</param>
public sealed record PatchProfileRequest(string? Language, string? Phone = null, bool? MarketingConsent = null);

/// <summary>Ендпоїнти черги, утримань, замовлень, платежів і кабінету вболівальника.</summary>
public static class SalesEndpoints
{
    /// <summary>Мапить ендпоїнти під <c>/api/v1/ticketing</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapSalesEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/ticketing");
        var fan = g.MapGroup("").RequireAuthorization(Policies.FanOnly);

        fan.MapPost("sale-events/{id:guid}/queue", async (Guid id, HttpContext http, TicketingDb db, ISaleQueue queue, IMembershipLookup members, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            var ev = await db.SaleEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.Status != SaleEventStatus.Draft, ct);
            if (ev is null) return ApiResults.Problem(Error.NotFound("ticketing.sale_event.not_found", "Подію продажу не знайдено"));
            if (ev.Status != SaleEventStatus.Open) return ApiResults.Problem(Error.Unprocessable("ticketing.sale.not_open", "Продаж не відкрито"));
            var member = await members.IsMemberAsync(f.Id, ct);
            var priorityHours = await db.GetIntAsync(SettingKeys.MemberPriorityHours, ct);
            var start = ev.OpensAt is null ? (DateTimeOffset?)null : member ? ev.OpensAt.Value.AddHours(-priorityHours) : ev.OpensAt.Value;
            if (start is not null && DateTimeOffset.UtcNow < start)
                return ApiResults.Problem(new Error("ticketing.queue.not_started", "Продаж ще не розпочато", ErrorType.Unprocessable, new Dictionary<string, object?> { ["startsAt"] = start }));
            var t = await queue.JoinAsync(id, f.Id, member);
            TicketingMetrics.ObserveQueue(await queue.LengthAsync(id));
            return Results.Ok(new QueueJoinResponse(t.QueueToken, t.Position));
        });

        fan.MapGet("queue/{token}", async (string token, HttpContext http, TicketingDb db, ISaleQueue queue, ShutdownState shutdown, CancellationToken ct) =>
        {
            var slots = shutdown.IsDraining ? 0 : await db.GetIntAsync(SettingKeys.QueueAdmitBatch, ct);
            var ttl = TimeSpan.FromMinutes(await db.GetIntAsync(SettingKeys.AdmissionMinutes, ct));
            var r = await queue.PollAsync(token, slots, ttl);
            if (r is null) return ApiResults.Problem(Error.NotFound("ticketing.queue.token_unknown", "Токен черги невідомий або допуск спливув; станьте в чергу знову"));
            if (r.Value.FanId != http.User.UserIdOf()) return ApiResults.Problem(Error.Forbidden("ticketing.queue.foreign_token", "Токен належить іншому користувачу"));
            TicketingMetrics.ObserveQueue(await queue.LengthAsync(r.Value.SaleEventId));
            return Results.Ok(new QueueStateResponse(r.Value.SaleEventId, r.Value.Status.Position, r.Value.Status.Admitted, r.Value.Status.AdmissionToken));
        });

        fan.MapPost("holds", async (CreateHoldRequest r, HttpContext http, TicketingDb db, HoldService holds, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            var res = await holds.CreateAsync(f.Id, r.SaleEventId, r.SeatIds ?? [], http.Request.Headers["X-Admission-Token"].FirstOrDefault(), ct);
            return res.IsSuccess ? Results.Created($"/api/v1/ticketing/holds/{res.Value.HoldId}", res.Value) : ApiResults.Problem(res.Error!);
        });

        fan.MapDelete("holds/{id:guid}", async (Guid id, HttpContext http, HoldService holds, CancellationToken ct) =>
            (await holds.ReleaseAsync(http.User.UserIdOf()!.Value, id, ct)).ToHttp());

        fan.MapPost("orders", async (CreateOrderRequest r, HttpContext http, TicketingDb db, OrderService orders, CancellationToken ct) =>
        {
            var key = http.Request.Headers["Idempotency-Key"].FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(key) || key.Length > 100) return ApiResults.Problem(Error.Validation("ticketing.order.idempotency_key_required", "Потрібен заголовок Idempotency-Key (до 100 символів)"));
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            var res = await orders.CreateAsync(f.Id, key, r.HoldId, ct);
            if (res.IsFailure) return ApiResults.Problem(res.Error!);
            var (o, existing) = res.Value;
            return existing ? Results.Ok(new { orderId = o.OrderId, paymentUrl = o.PaymentUrl, status = o.Status, total = o.Total, expiresAt = o.ExpiresAt })
                : Results.Created($"/api/v1/ticketing/me/orders/{o.OrderId}", new { orderId = o.OrderId, paymentUrl = o.PaymentUrl, status = o.Status, total = o.Total, expiresAt = o.ExpiresAt });
        });

        fan.MapGet("me/orders", async (HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var id = http.User.UserIdOf()!.Value;
            var list = await (from o in db.Orders.AsNoTracking() where o.FanId == id
                              join e0 in db.SaleEvents on o.SaleEventId equals e0.Id into es from e in es.DefaultIfEmpty()
                              orderby o.CreatedAt descending
                              select new MyOrderDto(o.Id, o.SaleEventId, e.Opponent, (DateTimeOffset?)e.KickoffAt, o.Status, o.TotalAmount, o.CreatedAt, o.ExpiresAt,
                                  o.Status == OrderStatus.PendingPayment ? o.PaymentUrl : null, o.Items.Count, o.SeasonTicketProductId)).ToListAsync(ct);
            return Results.Ok(list);
        });

        fan.MapGet("me/tickets", async (HttpContext http, TicketingDb db, CancellationToken ct) =>
            Results.Ok(await MyTickets(db, http.User.UserIdOf()!.Value).ToListAsync(ct)));

        fan.MapGet("me/tickets/{id:guid}/qr", async (Guid id, HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var t = await db.Tickets.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.FanId == http.User.UserIdOf(), ct);
            if (t is null) return ApiResults.Problem(Error.NotFound("ticketing.ticket.not_found", "Квиток не знайдено"));
            if (t.Status is not (TicketStatus.Active or TicketStatus.Used or TicketStatus.PendingDecision))
                return ApiResults.Problem(Error.Unprocessable("ticketing.ticket.no_qr", "Для цього квитка QR недоступний"));
            return Results.Content(Templates.QrSvg(t.QrToken), "image/svg+xml");
        });

        fan.MapGet("me/profile", async (HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            return Results.Ok(new ProfileDto(f.Id, f.Email, f.DisplayName, f.Language, f.Phone, f.MarketingConsent, f.ConsentChangedAt));
        });

        fan.MapPatch("me/profile", async (PatchProfileRequest r, HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            if (r.Language is not null)
            {
                if (r.Language is not ("uk" or "en")) return ApiResults.Problem(Error.Validation("ticketing.profile.invalid_language", "Підтримуються мови uk та en"));
                f.Language = r.Language;
            }
            if (r.Phone is not null) f.Phone = string.IsNullOrWhiteSpace(r.Phone) ? null : r.Phone.Trim();
            if (r.MarketingConsent is { } mc && mc != f.MarketingConsent) { f.MarketingConsent = mc; f.ConsentChangedAt = DateTimeOffset.UtcNow; }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ProfileDto(f.Id, f.Email, f.DisplayName, f.Language, f.Phone, f.MarketingConsent, f.ConsentChangedAt));
        });

        g.MapPost("payments/callback/{provider}", async (string provider, HttpRequest req, IEnumerable<IPaymentGateway> gateways, OrderService orders, CancellationToken ct) =>
        {
            var gw = gateways.FirstOrDefault(x => x.Provider == provider);
            if (gw is null) return ApiResults.Problem(Error.NotFound("ticketing.payment.unknown_provider", "Невідомий провайдер"));
            var cb = await gw.VerifyCallbackAsync(req);
            if (cb is null) return ApiResults.Problem(Error.Forbidden("ticketing.payment.bad_signature", "Недійсний підпис"));
            return (await orders.HandleCallbackAsync(cb, ct)).ToHttp();
        }).AllowAnonymous();

        g.MapGet("payments/fake/{paymentRef}", async (string paymentRef, TicketingDb db, FakePaymentGateway fake, IConfiguration cfg, CancellationToken ct) =>
        {
            var o = await db.Orders.AsNoTracking().FirstOrDefaultAsync(x => x.PaymentRef == paymentRef, ct);
            if (o is null) return Results.NotFound();
            var back = $"{(cfg["FanWeb:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/')}/orders/{o.Id}";
            var ok = fake.Sign(paymentRef, "success"); var bad = fake.Sign(paymentRef, "failed");
            var html = $$"""
                <!doctype html><html><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Fake payment</title>
                <style>body{font-family:sans-serif;max-width:420px;margin:40px auto;padding:0 16px}button{font-size:18px;padding:14px;margin:8px 0;width:100%;border-radius:8px;border:0;cursor:pointer}
                #ok{background:#2e7d32;color:#fff}#bad{background:#c62828;color:#fff}</style></head><body>
                <h2>Фейковий платіжний провайдер</h2><p>Сума: <b>{{o.TotalAmount:0.00}} {{o.Currency}}</b></p>
                <button id="ok">Оплатити успішно</button><button id="bad">Імітувати помилку оплати</button>
                <script>
                async function pay(status, sig){ await fetch('/api/v1/ticketing/payments/callback/fake',{method:'POST',headers:{'Content-Type':'application/json'},
                  body:JSON.stringify({paymentRef:'{{paymentRef}}',status:status,signature:sig})}); location.href='{{back}}'; }
                document.getElementById('ok').onclick=()=>pay('success','{{ok}}'); document.getElementById('bad').onclick=()=>pay('failed','{{bad}}');
                </script></body></html>
                """;
            return Results.Content(html, "text/html; charset=utf-8");
        }).AllowAnonymous();
    }

    /// <summary>Запит квитків вболівальника з даними матчу й місця.</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="fanId">Вболівальник.</param>
    public static IQueryable<TicketDto> MyTickets(TicketingDb db, Guid fanId) =>
        from t in db.Tickets.AsNoTracking()
        where t.FanId == fanId
        join e in db.SaleEvents on t.SaleEventId equals e.Id
        join s in db.Seats on t.SeatId equals s.Id
        join c in db.Sectors on s.SectorId equals c.Id
        orderby e.KickoffAt, c.Code, s.Row, s.Number
        select new TicketDto(t.Id, t.OrderId, t.SaleEventId, e.MatchId, e.Competition, e.Opponent, e.KickoffAt, c.Code, s.Row, s.Number, t.Price,
            t.Status, e.Status, e.PostponedTo, t.DecisionDeadline);
}

/// <summary>Фонові завдання Ticketing: спливання неоплачених замовлень і повтор повернень.</summary>
/// <param name="scopes">Фабрика областей DI.</param>
/// <param name="cfg">Конфігурація.</param>
/// <param name="log">Журнал.</param>
public sealed class TicketingMaintenanceWorker(IServiceScopeFactory scopes, IConfiguration cfg, ILogger<TicketingMaintenanceWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!cfg.GetValue("Maintenance:WorkerEnabled", true)) return;
        var every = TimeSpan.FromSeconds(cfg.GetValue("Maintenance:IntervalSeconds", 30));
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await Task.Delay(every, stoppingToken); await RunOnceAsync(scopes, stoppingToken); }
            catch (OperationCanceledException) { break; }
            catch (Exception e) { log.LogError(e, "Помилка фонового обслуговування Ticketing"); }
        }
    }

    /// <summary>Один прохід: спливання замовлень, повтор повернень.</summary>
    /// <param name="scopes">Фабрика областей DI.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task RunOnceAsync(IServiceScopeFactory scopes, CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var orders = scope.ServiceProvider.GetRequiredService<OrderService>();
        await orders.ExpireAsync(DateTimeOffset.UtcNow, ct);
        await scope.ServiceProvider.GetRequiredService<RefundService>().ProcessPendingAsync(ct);
    }
}
