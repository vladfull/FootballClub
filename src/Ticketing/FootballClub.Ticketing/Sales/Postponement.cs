using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.Venue;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using FootballClub.BuildingBlocks.Web;

namespace FootballClub.Ticketing.Sales;

/// <summary>Повернення коштів: ініціювання, виконання через платіжний адаптер, повтори.</summary>
public sealed class RefundService(TicketingDb db, IPaymentGateway gateway)
{
    /// <summary>Скільки хвилин «Processing» вважається завислим і береться повторно.</summary>
    private const int StaleMinutes = 5;

    /// <summary>
    /// Фіксує повернення за квитки одного замовлення в поточному контексті (без збереження): квитки стають <c>Refunded</c>
    /// (абонементні — <c>Cancelled</c>, без грошей), статус замовлення перераховується, створюється запис <see cref="Refund"/>.
    /// Власне виклик провайдера виконує <see cref="RunAsync"/> або фонове завдання.
    /// </summary>
    /// <param name="order">Замовлення (відстежуване).</param>
    /// <param name="tickets">Квитки замовлення, за які повертаються кошти (відстежувані).</param>
    /// <param name="reason">Причина.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Refund> InitiateAsync(Order order, IReadOnlyList<Ticket> tickets, string reason, CancellationToken ct)
    {
        foreach (var t in tickets) t.Status = t.Price > 0 ? TicketStatus.Refunded : TicketStatus.Cancelled;
        var amount = tickets.Sum(t => t.Price);
        var ids = tickets.Select(t => t.Id).ToList();
        var live = Ticket.Occupying;
        var remaining = await db.Tickets.CountAsync(t => t.OrderId == order.Id && !ids.Contains(t.Id) && live.Contains(t.Status), ct);
        if (order.Status is OrderStatus.Paid or OrderStatus.PartiallyRefunded)
            order.Status = remaining == 0 ? OrderStatus.Refunded : OrderStatus.PartiallyRefunded;
        var refund = new Refund { OrderId = order.Id, Amount = amount, Reason = reason, TicketIds = string.Join(',', tickets.Select(t => t.Id)) };
        db.Refunds.Add(refund);
        return refund;
    }

    /// <summary>
    /// Виконує повернення у провайдері. Запис спершу «захоплюється» (<c>Pending → Processing</c>), тож кілька екземплярів не повертають двічі.
    /// Невдача лишає <c>Pending</c> для повтору (до 10 спроб, далі <c>Failed</c>). Нульова сума провайдера не викликає.
    /// </summary>
    /// <param name="refund">Запис повернення.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<bool> RunAsync(Refund refund, CancellationToken ct)
    {
        var stale = DateTimeOffset.UtcNow.AddMinutes(-StaleMinutes);
        var claimed = await db.Refunds.Where(r => r.Id == refund.Id && (r.Status == "Pending" || (r.Status == "Processing" && r.ProcessingSince < stale)))
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, "Processing").SetProperty(r => r.ProcessingSince, DateTimeOffset.UtcNow), ct);
        if (claimed == 0) return false;
        await db.Entry(refund).ReloadAsync(ct);
        var order = await db.Orders.AsNoTracking().FirstAsync(o => o.Id == refund.OrderId, ct);
        RefundResult r = refund.Amount <= 0 ? new RefundResult(true, null) : await gateway.RefundAsync(order.PaymentRef ?? "", refund.Amount, ct);
        refund.Attempts++;
        if (r.Success)
        {
            refund.Status = "Done"; refund.ProviderRef = r.RefundRef; refund.CompletedAt = DateTimeOffset.UtcNow; refund.LastError = null;
            var tids = refund.TicketIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(Guid.Parse).ToList();
            if (tids.Count > 0 && refund.Amount > 0)
            {
                var ev = await (from t in db.Tickets.AsNoTracking() where tids.Contains(t.Id) join e in db.SaleEvents on t.SaleEventId equals e.Id select e).FirstAsync(ct);
                db.AddOutboxEvent(new TicketRefunded(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.NewGuid(), refund.OrderId, tids, refund.Amount));
                var fan = await db.Fans.AsNoTracking().FirstOrDefaultAsync(f => f.Id == order.FanId, ct);
                if (!string.IsNullOrWhiteSpace(fan?.Email))
                    db.AddOutboxEvent(Notifier.Email(Guid.NewGuid(), refund.Reason == "Cancelled" ? Notifier.CancelledRefund : Notifier.Refunded, fan, ev,
                        new Dictionary<string, string> { ["amount"] = refund.Amount.ToString("0.00") }));
            }
        }
        else
        {
            refund.LastError = r.Error; refund.Status = refund.Attempts >= 10 ? "Failed" : "Pending"; refund.ProcessingSince = null;
        }
        await db.SaveChangesAsync(ct);
        return r.Success;
    }

    /// <summary>Обробляє всі очікувані повернення (виклик із фонового завдання); гарантує ініціювання повернень за скасований матч.</summary>
    /// <param name="ct">Токен скасування.</param>
    public async Task<int> ProcessPendingAsync(CancellationToken ct)
    {
        var stale = DateTimeOffset.UtcNow.AddMinutes(-StaleMinutes);
        var pending = await db.Refunds.Where(r => r.Status == "Pending" || (r.Status == "Processing" && r.ProcessingSince < stale))
            .OrderBy(r => r.CreatedAt).Take(200).ToListAsync(ct);
        var done = 0;
        foreach (var r in pending) if (await RunAsync(r, ct)) done++;
        return done;
    }
}

/// <summary>Наслідки перенесення й скасування матчу для квитків.</summary>
public sealed class PostponementService(TicketingDb db, IConfiguration cfg, RefundService refunds)
{
    private string DecisionUrl(Guid ticketId) => $"{(cfg["FanWeb:BaseUrl"] ?? "http://localhost:5174").TrimEnd('/')}/tickets?decide={ticketId}";

    /// <summary>
    /// Усі чинні квитки події → <see cref="TicketStatus.PendingDecision"/>; кожен власник отримує лист (і SMS, якщо вказано телефон)
    /// з посиланням на рішення. Викликається в транзакції inbox-обробника.
    /// </summary>
    /// <param name="ev">Подія продажу (відстежувана, вже у стані Postponed).</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task OnPostponedAsync(SaleEvent ev, CancellationToken ct)
    {
        var active = await db.Tickets.Where(t => t.SaleEventId == ev.Id && t.Status == TicketStatus.Active).ToListAsync(ct);
        var days = cfg.GetValue("Ticketing:DecisionDays", 14);
        foreach (var t in active) { t.Status = TicketStatus.PendingDecision; t.DecisionDeadline = DateTimeOffset.UtcNow.AddDays(days); }
        var corr = Guid.NewGuid();
        var fanIds = active.Select(t => t.FanId).Distinct().ToList();
        var fans = await db.Fans.AsNoTracking().Where(f => fanIds.Contains(f.Id)).ToListAsync(ct);
        foreach (var fan in fans)
        {
            var first = active.First(t => t.FanId == fan.Id);
            var data = new Dictionary<string, string> { ["decisionUrl"] = DecisionUrl(first.Id), ["count"] = active.Count(t => t.FanId == fan.Id).ToString() };
            if (!string.IsNullOrWhiteSpace(fan.Email)) db.AddOutboxEvent(Notifier.Email(corr, Notifier.PostponedDecision, fan, ev, data));
            if (!string.IsNullOrWhiteSpace(fan.Phone))
                db.AddOutboxEvent(Notifier.Email(corr, Notifier.PostponedDecision, fan, ev, data) with { EventId = Guid.CreateVersion7(), Channel = "sms", Recipients = [fan.Phone!] });
        }
    }

    /// <summary>
    /// Матч скасовано: усі чинні квитки (<c>Active</c>, <c>PendingDecision</c>) повертаються. Тут лише фіксуються записи повернення (<c>Pending</c>)
    /// в одній транзакції з обробкою події; кошти у провайдері повертає фонове завдання — це гарантує ініціювання в межах 24 год,
    /// навіть якщо провайдер тимчасово недоступний.
    /// </summary>
    /// <param name="ev">Подія продажу.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task OnCancelledAsync(SaleEvent ev, CancellationToken ct)
    {
        var live = await db.Tickets.Where(t => t.SaleEventId == ev.Id && (t.Status == TicketStatus.Active || t.Status == TicketStatus.PendingDecision)).ToListAsync(ct);
        foreach (var grp in live.Where(t => t.OrderId is not null).GroupBy(t => t.OrderId!.Value))
        {
            var order = await db.Orders.FirstAsync(o => o.Id == grp.Key, ct);
            await refunds.InitiateAsync(order, grp.ToList(), "Cancelled", ct);
        }
        foreach (var t in live.Where(t => t.OrderId is null)) t.Status = TicketStatus.Cancelled;
    }

    /// <summary>Рішення вболівальника щодо квитка перенесеного матчу: залишити або повернути кошти.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="ticketId">Квиток.</param>
    /// <param name="decision"><c>keep</c> або <c>refund</c>.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result> DecideAsync(Guid fanId, Guid ticketId, string decision, CancellationToken ct)
    {
        if (decision is not ("keep" or "refund")) return Result.Failure(Error.Validation("ticketing.decision.invalid", "Рішення має бути keep або refund"));
        var t = await db.Tickets.FirstOrDefaultAsync(x => x.Id == ticketId && x.FanId == fanId, ct);
        if (t is null) return Result.Failure(Error.NotFound("ticketing.ticket.not_found", "Квиток не знайдено"));
        if (t.Status != TicketStatus.PendingDecision) return Result.Failure(Error.Unprocessable("ticketing.ticket.not_pending_decision", "Для квитка не очікується рішення"));
        if (decision == "keep")
        {
            t.Status = TicketStatus.Active; t.DecisionDeadline = null;
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }
        Refund? refund = null;
        if (t.OrderId is null) { t.Status = TicketStatus.Cancelled; t.DecisionDeadline = null; }
        else
        {
            var order = await db.Orders.FirstAsync(o => o.Id == t.OrderId, ct);
            refund = await refunds.InitiateAsync(order, [t], "Postponed", ct);
            t.DecisionDeadline = null;
        }
        await db.SaveChangesAsync(ct);
        if (refund is not null) await refunds.RunAsync(refund, ct);
        return Result.Success();
    }
}

/// <summary>Тіло рішення вболівальника.</summary>
/// <param name="Decision"><c>keep</c> або <c>refund</c>.</param>
public sealed record DecisionRequest(string? Decision);

/// <summary>Ендпоїнт рішення щодо квитка перенесеного матчу.</summary>
public static class PostponementEndpoints
{
    /// <summary>Мапить <c>POST /api/v1/ticketing/me/tickets/{id}/decision</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapPostponementEndpoints(this IEndpointRouteBuilder app) =>
        app.MapPost("/api/v1/ticketing/me/tickets/{id:guid}/decision", async (Guid id, DecisionRequest r, HttpContext http, PostponementService svc, CancellationToken ct) =>
            (await svc.DecideAsync(http.User.UserIdOf()!.Value, id, r.Decision ?? "", ct)).ToHttp()).RequireAuthorization(Policies.FanOnly);
}
