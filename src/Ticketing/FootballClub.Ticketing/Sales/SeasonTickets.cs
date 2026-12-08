using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.Venue;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FootballClub.Ticketing.Sales;

/// <summary>Вид абонемента.</summary>
public enum SeasonKind
{
    /// <summary>Абонемент на весь сезон.</summary>
    FullSeason,
    /// <summary>Абонемент на половину сезону.</summary>
    HalfSeason
}

/// <summary>Статус абонемента.</summary>
public enum SeasonTicketStatus
{
    /// <summary>Очікує оплати (місце резервується).</summary>
    PendingPayment,
    /// <summary>Чинний.</summary>
    Active,
    /// <summary>Скасований (неоплачений або повернений).</summary>
    Cancelled
}

/// <summary>Продукт абонемента: сезон, період дії, ціна.</summary>
public sealed class SeasonTicketProduct
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Сезон, напр. <c>2026/27</c>.</summary>
    public string Season { get; set; } = "";
    /// <summary>Вид.</summary>
    public SeasonKind Kind { get; set; }
    /// <summary>Назва для відображення.</summary>
    public string Name { get; set; } = "";
    /// <summary>Ціна, UAH.</summary>
    public decimal Price { get; set; }
    /// <summary>Початок дії (включно).</summary>
    public DateTimeOffset ValidFrom { get; set; }
    /// <summary>Кінець дії (включно).</summary>
    public DateTimeOffset ValidTo { get; set; }
    /// <summary>Чи доступний для купівлі.</summary>
    public bool IsActive { get; set; } = true;
}

/// <summary>Абонемент вболівальника із закріпленим місцем.</summary>
public sealed class SeasonTicket
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Продукт.</summary>
    public Guid ProductId { get; set; }
    /// <summary>Власник.</summary>
    public Guid FanId { get; set; }
    /// <summary>Закріплене місце.</summary>
    public Guid SeatId { get; set; }
    /// <summary>Статус.</summary>
    public SeasonTicketStatus Status { get; set; } = SeasonTicketStatus.PendingPayment;
    /// <summary>Замовлення оплати.</summary>
    public Guid? OrderId { get; set; }
    /// <summary>Створено.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Тіло створення/зміни продукту абонемента.</summary>
/// <param name="Season">Сезон.</param>
/// <param name="Kind">Вид.</param>
/// <param name="Name">Назва.</param>
/// <param name="Price">Ціна.</param>
/// <param name="ValidFrom">Початок дії.</param>
/// <param name="ValidTo">Кінець дії.</param>
/// <param name="IsActive">Чи доступний.</param>
public sealed record SeasonProductRequest(string? Season, SeasonKind? Kind, string? Name, decimal? Price, DateTimeOffset? ValidFrom, DateTimeOffset? ValidTo, bool? IsActive);

/// <summary>Продукт абонемента у відповіді.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Season">Сезон.</param>
/// <param name="Kind">Вид.</param>
/// <param name="Name">Назва.</param>
/// <param name="Price">Ціна.</param>
/// <param name="ValidFrom">Початок дії.</param>
/// <param name="ValidTo">Кінець дії.</param>
/// <param name="IsActive">Чи доступний.</param>
public sealed record SeasonProductDto(Guid Id, string Season, SeasonKind Kind, string Name, decimal Price, DateTimeOffset ValidFrom, DateTimeOffset ValidTo, bool IsActive);

/// <summary>Тіло купівлі абонемента.</summary>
/// <param name="ProductId">Продукт.</param>
/// <param name="SeatId">Закріплене місце.</param>
public sealed record BuySeasonTicketRequest(Guid ProductId, Guid SeatId);

/// <summary>Абонемент у кабінеті.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="ProductId">Продукт.</param>
/// <param name="Season">Сезон.</param>
/// <param name="Kind">Вид.</param>
/// <param name="Status">Статус.</param>
/// <param name="SectorCode">Сектор.</param>
/// <param name="Row">Ряд.</param>
/// <param name="Number">Місце.</param>
/// <param name="ValidFrom">Початок дії.</param>
/// <param name="ValidTo">Кінець дії.</param>
public sealed record SeasonTicketDto(Guid Id, Guid ProductId, string Season, SeasonKind Kind, SeasonTicketStatus Status, string SectorCode, int Row, int Number,
    DateTimeOffset ValidFrom, DateTimeOffset ValidTo);

/// <summary>Логіка абонементів: покупка, оплата, автоматичні квитки на домашні матчі в межах дії.</summary>
public sealed class SeasonTicketService(TicketingDb db, IPaymentGateway gateway, IConfiguration cfg, ILogger<SeasonTicketService> log)
{
    /// <summary>Створює абонемент (очікує оплати) і замовлення; повтор із тим самим ключем повертає те саме замовлення.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="key">Ключ ідемпотентності.</param>
    /// <param name="productId">Продукт.</param>
    /// <param name="seatId">Місце.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result<(OrderDto Order, bool Existing)>> BuyAsync(Guid fanId, string key, Guid productId, Guid seatId, CancellationToken ct)
    {
        var existing = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.IdempotencyKey == key, ct);
        if (existing is not null)
            return existing.FanId == fanId ? Result<(OrderDto, bool)>.Success((OrderService.ToDto(existing), true))
                : Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.order.idempotency_key_conflict", "Ключ ідемпотентності вже використано іншим користувачем"));

        var p = await db.Set<SeasonTicketProduct>().AsNoTracking().FirstOrDefaultAsync(x => x.Id == productId, ct);
        if (p is null || !p.IsActive) return Result<(OrderDto, bool)>.Failure(Error.NotFound("ticketing.season.product_not_found", "Абонемент недоступний"));
        if (p.ValidTo < DateTimeOffset.UtcNow) return Result<(OrderDto, bool)>.Failure(Error.Unprocessable("ticketing.season.expired", "Строк дії абонемента минув"));
        var seat = await (from s in db.Seats.AsNoTracking() where s.Id == seatId
                          join c in db.Sectors on s.SectorId equals c.Id select new { c.IsAwayFans }).FirstOrDefaultAsync(ct);
        if (seat is null) return Result<(OrderDto, bool)>.Failure(Error.NotFound("ticketing.season.seat_not_found", "Місце не знайдено"));
        if (seat.IsAwayFans) return Result<(OrderDto, bool)>.Failure(Error.Unprocessable("ticketing.season.away_sector", "Місце у гостьовому секторі не продається за абонементом"));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({seatId.ToString()}, 0))", ct);
        var overlap = await (from st in db.Set<SeasonTicket>() where st.SeatId == seatId && st.Status != SeasonTicketStatus.Cancelled
                             join pr in db.Set<SeasonTicketProduct>() on st.ProductId equals pr.Id
                             where pr.ValidFrom <= p.ValidTo && p.ValidFrom <= pr.ValidTo select st.Id).AnyAsync(ct);
        if (overlap) return Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.season.seat_taken", "Місце вже закріплене за іншим абонементом на цей період"));
        var taken = await (from t in db.Tickets where t.SeatId == seatId && Ticket.Occupying.Contains(t.Status)
                           join e in db.SaleEvents on t.SaleEventId equals e.Id
                           where e.KickoffAt >= p.ValidFrom && e.KickoffAt <= p.ValidTo && e.KickoffAt > DateTimeOffset.UtcNow select t.Id).AnyAsync(ct);
        if (taken) return Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.season.seat_taken", "На місце вже є квитки на матчі в період абонемента"));

        var minutes = await db.GetIntAsync(SettingKeys.OrderPaymentMinutes, ct);
        var order = new Order
        {
            FanId = fanId, SeasonTicketProductId = productId, IdempotencyKey = key, Provider = gateway.Provider, TotalAmount = p.Price,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(minutes),
        };
        var session = await gateway.CreatePaymentAsync(order.Id, order.TotalAmount, order.Currency, $"{(cfg["FanWeb:BaseUrl"] ?? "http://localhost:5174").TrimEnd('/')}/orders/{order.Id}", ct);
        order.PaymentRef = session.PaymentRef; order.PaymentUrl = session.PaymentUrl;
        db.Orders.Add(order);
        db.Set<SeasonTicket>().Add(new SeasonTicket { ProductId = productId, FanId = fanId, SeatId = seatId, OrderId = order.Id });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            await tx.RollbackAsync(ct); db.ChangeTracker.Clear();
            var winner = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.IdempotencyKey == key, ct);
            return winner is not null && winner.FanId == fanId ? Result<(OrderDto, bool)>.Success((OrderService.ToDto(winner), true))
                : Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.season.seat_taken", "Місце вже закріплене"));
        }
        TicketingMetrics.OrdersCreated.Add(1);
        return Result<(OrderDto, bool)>.Success((OrderService.ToDto(order), false));
    }

    /// <summary>Оплата замовлення абонемента: активує абонемент, видає квитки на наявні майбутні матчі, публікує подію.</summary>
    /// <param name="order">Замовлення.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result> HandlePaymentAsync(Order order, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claimed = await db.Orders.Where(o => o.Id == order.Id && (o.Status == OrderStatus.PendingPayment || o.Status == OrderStatus.Expired))
            .ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, OrderStatus.Paid).SetProperty(o => o.PaidAt, DateTimeOffset.UtcNow), ct);
        if (claimed == 0) return Result.Success();
        var st = await db.Set<SeasonTicket>().FirstAsync(s => s.OrderId == order.Id, ct);
        st.Status = SeasonTicketStatus.Active;
        var product = await db.Set<SeasonTicketProduct>().AsNoTracking().FirstAsync(p => p.Id == st.ProductId, ct);
        var stadium = await (from se in db.Seats where se.Id == st.SeatId join c in db.Sectors on se.SectorId equals c.Id select c.StadiumId).FirstAsync(ct);
        var events = await db.SaleEvents.Where(e => e.StadiumId == stadium && e.KickoffAt >= product.ValidFrom && e.KickoffAt <= product.ValidTo && e.KickoffAt > DateTimeOffset.UtcNow
            && e.Status != SaleEventStatus.Cancelled && e.Status != SaleEventStatus.Closed).ToListAsync(ct);
        foreach (var e in events) await IssueAsync(st, e, ct);
        db.AddOutboxEvent(new SeasonTicketSold(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.NewGuid(), st.Id, st.ProductId, order.TotalAmount));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Result.Success();
    }

    /// <summary>Скасовує неоплачений абонемент замовлення (звільняє місце).</summary>
    /// <param name="orderId">Замовлення.</param>
    /// <param name="ct">Токен скасування.</param>
    public Task<int> CancelPendingAsync(Guid orderId, CancellationToken ct) =>
        db.Set<SeasonTicket>().Where(s => s.OrderId == orderId && s.Status == SeasonTicketStatus.PendingPayment)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Status, SeasonTicketStatus.Cancelled), ct);

    /// <summary>
    /// Додає в контекст квиток абонемента на подію, якщо місця немає чинного квитка. Збереження — на виклику; конфлікт місця
    /// (хтось купив його раніше) пропускається з попередженням у журналі — для нових подій конфлікту не буває: вони ще <c>Draft</c>.
    /// </summary>
    /// <param name="st">Абонемент.</param>
    /// <param name="ev">Подія продажу.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task IssueAsync(SeasonTicket st, SaleEvent ev, CancellationToken ct)
    {
        if (!await (from se in db.Seats where se.Id == st.SeatId join c in db.Sectors on se.SectorId equals c.Id select c.StadiumId == ev.StadiumId).FirstOrDefaultAsync(ct)) return;
        var occupied = await db.Tickets.AnyAsync(t => t.SaleEventId == ev.Id && t.SeatId == st.SeatId && Ticket.Occupying.Contains(t.Status), ct);
        if (occupied || db.ChangeTracker.Entries<Ticket>().Any(x => x.Entity.SaleEventId == ev.Id && x.Entity.SeatId == st.SeatId))
        {
            log.LogWarning("Місце абонемента {SeasonTicketId} уже зайняте на подію {SaleEventId}", st.Id, ev.Id);
            return;
        }
        db.Tickets.Add(new Ticket { SaleEventId = ev.Id, SeatId = st.SeatId, FanId = st.FanId, SeasonTicketId = st.Id, Price = 0 });
    }

    /// <summary>
    /// Для нової події продажу резервує закріплені місця всіх чинних абонементів, що діють на дату матчу.
    /// Викликається в тій самій транзакції, що й створення події.
    /// </summary>
    /// <param name="ev">Нова подія продажу.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task IssueForNewEventAsync(SaleEvent ev, CancellationToken ct)
    {
        var due = await (from st in db.Set<SeasonTicket>() where st.Status == SeasonTicketStatus.Active
                         join p in db.Set<SeasonTicketProduct>() on st.ProductId equals p.Id
                         where p.ValidFrom <= ev.KickoffAt && ev.KickoffAt <= p.ValidTo select st).ToListAsync(ct);
        foreach (var st in due) await IssueAsync(st, ev, ct);
    }
}

/// <summary>Ендпоїнти абонементів.</summary>
public static class SeasonTicketEndpoints
{
    private static SeasonProductDto ToDto(SeasonTicketProduct p) => new(p.Id, p.Season, p.Kind, p.Name, p.Price, p.ValidFrom, p.ValidTo, p.IsActive);

    /// <summary>Мапить ендпоїнти під <c>/api/v1/ticketing</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapSeasonTicketEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/ticketing");

        g.MapGet("season-ticket-products", async (HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var admin = http.User.RolesOf().Contains(Roles.TicketManager);
            var q = db.Set<SeasonTicketProduct>().AsNoTracking().AsQueryable();
            if (!admin) q = q.Where(p => p.IsActive && p.ValidTo > DateTimeOffset.UtcNow);
            return Results.Ok((await q.OrderBy(p => p.ValidFrom).ToListAsync(ct)).Select(ToDto));
        });

        var admin = g.MapGroup("season-ticket-products").RequireAuthorization(Policies.TicketingAdmin);
        admin.MapPost("", async (SeasonProductRequest r, TicketingDb db, CancellationToken ct) =>
        {
            var err = Validate(r, requireAll: true);
            if (err is not null) return ApiResults.Problem(err);
            var p = new SeasonTicketProduct
            {
                Season = r.Season!.Trim(), Kind = r.Kind!.Value, Name = string.IsNullOrWhiteSpace(r.Name) ? $"{r.Season} {r.Kind}" : r.Name.Trim(),
                Price = r.Price!.Value, ValidFrom = r.ValidFrom!.Value, ValidTo = r.ValidTo!.Value, IsActive = r.IsActive ?? true,
            };
            db.Set<SeasonTicketProduct>().Add(p); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/ticketing/season-ticket-products/{p.Id}", ToDto(p));
        });
        admin.MapPatch("{id:guid}", async (Guid id, SeasonProductRequest r, TicketingDb db, CancellationToken ct) =>
        {
            var p = await db.Set<SeasonTicketProduct>().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return ApiResults.Problem(Error.NotFound("ticketing.season.product_not_found", "Продукт не знайдено"));
            var err = Validate(r, requireAll: false); if (err is not null) return ApiResults.Problem(err);
            var sold = await db.Set<SeasonTicket>().AnyAsync(s => s.ProductId == id && s.Status != SeasonTicketStatus.Cancelled, ct);
            if (sold && (r.Price is not null || r.ValidFrom is not null || r.ValidTo is not null || r.Kind is not null))
                return ApiResults.Problem(Error.Conflict("ticketing.season.product_sold", "Продукт уже продано: змінювати можна лише назву й доступність"));
            if (r.Season is not null) p.Season = r.Season.Trim();
            if (r.Name is not null) p.Name = r.Name.Trim();
            if (r.Kind is not null) p.Kind = r.Kind.Value;
            if (r.Price is not null) p.Price = r.Price.Value;
            if (r.ValidFrom is not null) p.ValidFrom = r.ValidFrom.Value;
            if (r.ValidTo is not null) p.ValidTo = r.ValidTo.Value;
            if (r.IsActive is not null) p.IsActive = r.IsActive.Value;
            if (p.ValidTo <= p.ValidFrom) return ApiResults.Problem(Error.Validation("ticketing.season.invalid_period", "Кінець дії має бути пізніше за початок"));
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(p));
        });
        admin.MapDelete("{id:guid}", async (Guid id, TicketingDb db, CancellationToken ct) =>
        {
            var p = await db.Set<SeasonTicketProduct>().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return ApiResults.Problem(Error.NotFound("ticketing.season.product_not_found", "Продукт не знайдено"));
            if (await db.Set<SeasonTicket>().AnyAsync(s => s.ProductId == id, ct)) return ApiResults.Problem(Error.Conflict("ticketing.season.product_sold", "Продукт має абонементи; вимкніть його замість видалення"));
            db.Remove(p); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        var fan = g.MapGroup("").RequireAuthorization(Policies.FanOnly);
        fan.MapPost("season-tickets", async (BuySeasonTicketRequest r, HttpContext http, TicketingDb db, SeasonTicketService svc, CancellationToken ct) =>
        {
            var key = http.Request.Headers["Idempotency-Key"].FirstOrDefault()?.Trim();
            if (string.IsNullOrEmpty(key) || key.Length > 100) return ApiResults.Problem(Error.Validation("ticketing.order.idempotency_key_required", "Потрібен заголовок Idempotency-Key (до 100 символів)"));
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            var res = await svc.BuyAsync(f.Id, key, r.ProductId, r.SeatId, ct);
            if (res.IsFailure) return ApiResults.Problem(res.Error!);
            var (o, existing) = res.Value;
            var body = new { orderId = o.OrderId, paymentUrl = o.PaymentUrl, status = o.Status, total = o.Total, expiresAt = o.ExpiresAt };
            return existing ? Results.Ok(body) : Results.Created($"/api/v1/ticketing/me/orders/{o.OrderId}", body);
        });
        fan.MapGet("me/season-tickets", async (HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var id = http.User.UserIdOf()!.Value;
            var list = await (from st in db.Set<SeasonTicket>().AsNoTracking() where st.FanId == id && st.Status != SeasonTicketStatus.Cancelled
                              join p in db.Set<SeasonTicketProduct>() on st.ProductId equals p.Id
                              join s in db.Seats on st.SeatId equals s.Id join c in db.Sectors on s.SectorId equals c.Id
                              orderby p.ValidFrom
                              select new SeasonTicketDto(st.Id, st.ProductId, p.Season, p.Kind, st.Status, c.Code, s.Row, s.Number, p.ValidFrom, p.ValidTo)).ToListAsync(ct);
            return Results.Ok(list);
        });
    }

    private static Error? Validate(SeasonProductRequest r, bool requireAll)
    {
        if (requireAll && (string.IsNullOrWhiteSpace(r.Season) || r.Kind is null || r.Price is null || r.ValidFrom is null || r.ValidTo is null))
            return Error.Validation("ticketing.season.fields_required", "Потрібні season, kind, price, validFrom, validTo");
        if (r.Price is <= 0) return Error.Validation("ticketing.season.invalid_price", "Ціна має бути додатною");
        if (r.ValidFrom is not null && r.ValidTo is not null && r.ValidTo <= r.ValidFrom) return Error.Validation("ticketing.season.invalid_period", "Кінець дії має бути пізніше за початок");
        return null;
    }
}
