using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.Venue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace FootballClub.Ticketing.Sales;

/// <summary>Місце утримання у відповіді.</summary>
/// <param name="SeatId">Місце.</param>
/// <param name="SectorCode">Код сектора.</param>
/// <param name="Row">Ряд.</param>
/// <param name="Number">Номер.</param>
/// <param name="Price">Ціна, UAH.</param>
public sealed record HoldSeatDto(Guid SeatId, string SectorCode, int Row, int Number, decimal Price);

/// <summary>Утримання у відповіді API.</summary>
/// <param name="HoldId">Утримання.</param>
/// <param name="SaleEventId">Подія.</param>
/// <param name="ExpiresAt">Коли спливе.</param>
/// <param name="Seats">Місця.</param>
/// <param name="Total">Сума.</param>
public sealed record HoldDto(Guid HoldId, Guid SaleEventId, DateTimeOffset ExpiresAt, IReadOnlyList<HoldSeatDto> Seats, decimal Total);

/// <summary>Замовлення у відповіді API.</summary>
/// <param name="OrderId">Замовлення.</param>
/// <param name="Status">Статус.</param>
/// <param name="Total">Сума.</param>
/// <param name="Currency">Валюта.</param>
/// <param name="ExpiresAt">Строк оплати.</param>
/// <param name="PaymentUrl">Посилання на оплату.</param>
public sealed record OrderDto(Guid OrderId, OrderStatus Status, decimal Total, string Currency, DateTimeOffset ExpiresAt, string? PaymentUrl);

/// <summary>Спільні операції з вболівальниками.</summary>
public static class FanDirectory
{
    /// <summary>Створює або оновлює запис вболівальника з даних токена (<c>sub</c>, <c>email</c>, <c>name</c>).</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="user">Користувач із токена.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task<Fan> EnsureAsync(TicketingDb db, ClaimsPrincipal user, CancellationToken ct)
    {
        var id = Guid.Parse(user.FindFirstValue("sub")!);
        var email = user.FindFirstValue("email"); var name = user.FindFirstValue("name");
        var fan = await db.Fans.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (fan is null)
        {
            fan = new Fan { Id = id, Email = email, DisplayName = name };
            db.Fans.Add(fan);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { db.Entry(fan).State = EntityState.Detached; fan = await db.Fans.FirstAsync(f => f.Id == id, ct); }
        }
        else if ((email is not null && fan.Email != email) || (name is not null && fan.DisplayName != name))
        {
            fan.Email = email ?? fan.Email; fan.DisplayName = name ?? fan.DisplayName;
            await db.SaveChangesAsync(ct);
        }
        return fan;
    }
}

/// <summary>Утримання місць: перевірки правил продажу + атомарне утримання в Redis.</summary>
public sealed class HoldService(TicketingDb db, ISeatHoldStore holds, ISaleQueue queue)
{
    /// <summary>Рядок «місце з ціною» для обчислень.</summary>
    /// <param name="SeatId">Місце.</param>
    /// <param name="SectorId">Сектор.</param>
    /// <param name="SectorCode">Код сектора.</param>
    /// <param name="Row">Ряд.</param>
    /// <param name="Number">Номер.</param>
    /// <param name="Price">Ціна.</param>
    /// <param name="IsOpen">Чи відкритий сектор.</param>
    public sealed record SeatPriceRow(Guid SeatId, Guid SectorId, string SectorCode, int Row, int Number, decimal Price, bool IsOpen);

    /// <summary>Місця події з цінами; відсутні в схемі події місця не повертаються.</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="seatIds">Місця.</param>
    /// <param name="ct">Токен скасування.</param>
    public static Task<List<SeatPriceRow>> PricesAsync(TicketingDb db, Guid saleEventId, IReadOnlyCollection<Guid> seatIds, CancellationToken ct) =>
        (from seat in db.Seats.AsNoTracking().Where(s => seatIds.Contains(s.Id))
         join sec in db.Sectors on seat.SectorId equals sec.Id
         join ss in db.SaleSectors.Where(x => x.SaleEventId == saleEventId) on sec.Id equals ss.SectorId
         join sp in db.SeatPrices.Where(x => x.SaleEventId == saleEventId) on sec.Id equals sp.SectorId
         join pc in db.PriceCategories on sp.PriceCategoryId equals pc.Id
         select new SeatPriceRow(seat.Id, sec.Id, sec.Code, seat.Row, seat.Number, pc.Price, ss.IsOpen)).ToListAsync(ct);

    /// <summary>Створює утримання; усі місця або жодного.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="saleEventId">Подія.</param>
    /// <param name="seatIds">Місця.</param>
    /// <param name="admissionToken">Токен допуску з черги.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result<HoldDto>> CreateAsync(Guid fanId, Guid saleEventId, IReadOnlyList<Guid> seatIds, string? admissionToken, CancellationToken ct)
    {
        var ids = seatIds.Distinct().ToList();
        var max = await db.GetIntAsync(SettingKeys.MaxSeatsPerOrder, ct);
        if (ids.Count == 0) return Result<HoldDto>.Failure(Error.Validation("ticketing.hold.no_seats", "Оберіть хоча б одне місце"));
        if (ids.Count > max) return Result<HoldDto>.Failure(Error.Validation("ticketing.hold.too_many_seats", $"Не більше {max} місць у замовленні"));
        var ev = await db.SaleEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == saleEventId, ct);
        if (ev is null || ev.Status == SaleEventStatus.Draft) return Result<HoldDto>.Failure(Error.NotFound("ticketing.sale_event.not_found", "Подію продажу не знайдено"));
        if (ev.Status != SaleEventStatus.Open) return Result<HoldDto>.Failure(Error.Unprocessable("ticketing.sale.not_open", "Продаж не відкрито"));
        if (string.IsNullOrEmpty(admissionToken) || !await queue.ValidateAdmissionAsync(admissionToken, saleEventId, fanId))
            return Result<HoldDto>.Failure(Error.Forbidden("ticketing.queue.not_admitted", "Потрібен чинний допуск із черги (X-Admission-Token)"));

        var rows = await PricesAsync(db, saleEventId, ids, ct);
        if (rows.Count != ids.Count || rows.Any(r => !r.IsOpen))
            return Result<HoldDto>.Failure(Error.Unprocessable("ticketing.hold.seat_unavailable", "Місце не належить відкритому сектору події"));

        var live = Ticket.Occupying;
        var taken = await db.Tickets.AsNoTracking().Where(t => t.SaleEventId == saleEventId && ids.Contains(t.SeatId) && live.Contains(t.Status)).Select(t => t.SeatId).FirstOrDefaultAsync(ct);
        if (taken != Guid.Empty) return Result<HoldDto>.Failure(Error.Conflict("ticketing.hold.conflict", "Місце вже продане", new Dictionary<string, object?> { ["seatId"] = taken }));

        var sold = await db.Tickets.CountAsync(t => t.SaleEventId == saleEventId && live.Contains(t.Status), ct);
        if (sold + ids.Count > ev.SaleLimit) return Result<HoldDto>.Failure(Error.Conflict("ticketing.sale.limit_reached", "Ліміт продажу вичерпано"));

        var prev = await holds.GetFanHoldAsync(saleEventId, fanId);
        if (prev is not null && !await db.Orders.AnyAsync(o => o.HoldId == prev.HoldId, ct)) await holds.ReleaseAsync(prev);

        var ttl = TimeSpan.FromMinutes(await db.GetIntAsync(SettingKeys.HoldMinutes, ct));
        var holdId = Guid.NewGuid();
        var res = await holds.AcquireAsync(saleEventId, holdId, fanId, rows.Select(r => new HeldSeat(r.SeatId, r.SectorId)).ToList(), ttl, ev.SaleLimit - sold);
        switch (res.Outcome)
        {
            case HoldOutcome.Conflict:
                TicketingMetrics.SeatHoldConflicts.Add(1);
                return Result<HoldDto>.Failure(Error.Conflict("ticketing.hold.conflict", "Місце вже утримує інший вболівальник", new Dictionary<string, object?> { ["seatId"] = res.ConflictSeatId }));
            case HoldOutcome.LimitReached:
                return Result<HoldDto>.Failure(Error.Conflict("ticketing.sale.limit_reached", "Ліміт продажу вичерпано"));
        }
        var soldNow = await db.Tickets.AsNoTracking().Where(t => t.SaleEventId == saleEventId && ids.Contains(t.SeatId) && live.Contains(t.Status)).Select(t => t.SeatId).FirstOrDefaultAsync(ct);
        if (soldNow != Guid.Empty)
        {
            await holds.ReleaseAsync(new HoldInfo(holdId, fanId, saleEventId, rows.Select(r => new HeldSeat(r.SeatId, r.SectorId)).ToList(), DateTimeOffset.UtcNow.Add(ttl)));
            TicketingMetrics.SeatHoldConflicts.Add(1);
            return Result<HoldDto>.Failure(Error.Conflict("ticketing.hold.conflict", "Місце вже продане", new Dictionary<string, object?> { ["seatId"] = soldNow }));
        }
        var expires = DateTimeOffset.UtcNow.Add(ttl);
        return Result<HoldDto>.Success(new HoldDto(holdId, saleEventId, expires,
            rows.Select(r => new HoldSeatDto(r.SeatId, r.SectorCode, r.Row, r.Number, r.Price)).ToList(), rows.Sum(r => r.Price)));
    }

    /// <summary>Звільняє власне утримання вболівальника.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="holdId">Утримання.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result> ReleaseAsync(Guid fanId, Guid holdId, CancellationToken ct)
    {
        var h = await holds.GetAsync(holdId);
        if (h is null || h.FanId != fanId) return Result.Failure(Error.NotFound("ticketing.hold.not_found", "Утримання не знайдено або спливло"));
        if (await db.Orders.AnyAsync(o => o.HoldId == holdId && o.Status == OrderStatus.PendingPayment, ct))
            return Result.Failure(Error.Conflict("ticketing.hold.has_order", "Для утримання вже створено замовлення"));
        await holds.ReleaseAsync(h);
        return Result.Success();
    }
}

/// <summary>Створення замовлень, обробка платежів, повернення, спливання.</summary>
public sealed class OrderService(TicketingDb db, ISeatHoldStore holds, ISaleQueue queue, IPaymentGateway gateway, IConfiguration cfg,
    ILoyaltyHook loyalty, SeasonTicketService seasons, RefundService refunds, ILogger<OrderService> log)
{
    /// <summary>Створює замовлення з утримання; повтор із тим самим <paramref name="idempotencyKey"/> повертає те саме замовлення.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="idempotencyKey">Ключ ідемпотентності.</param>
    /// <param name="holdId">Утримання.</param>
    /// <param name="ct">Токен скасування.</param>
    /// <returns>Замовлення й ознака того, що воно вже існувало (HTTP 200 замість 201).</returns>
    public async Task<Result<(OrderDto Order, bool Existing)>> CreateAsync(Guid fanId, string idempotencyKey, Guid holdId, CancellationToken ct)
    {
        var existing = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.IdempotencyKey == idempotencyKey, ct);
        if (existing is not null) return Reuse(existing, fanId);

        var hold = await holds.GetAsync(holdId);
        if (hold is null || hold.FanId != fanId) return Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.hold.expired", "Утримання спливло або не знайдено"));
        if (!await holds.IsIntactAsync(hold)) return Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.hold.expired", "Утримання спливло"));
        var ev = await db.SaleEvents.AsNoTracking().FirstAsync(e => e.Id == hold.SaleEventId, ct);
        if (ev.Status != SaleEventStatus.Open) return Result<(OrderDto, bool)>.Failure(Error.Unprocessable("ticketing.sale.not_open", "Продаж не відкрито"));

        var rows = await HoldService.PricesAsync(db, hold.SaleEventId, hold.Seats.Select(s => s.SeatId).ToList(), ct);
        var minutes = await db.GetIntAsync(SettingKeys.OrderPaymentMinutes, ct);
        var ttl = TimeSpan.FromMinutes(minutes);
        var order = new Order
        {
            FanId = fanId, SaleEventId = hold.SaleEventId, IdempotencyKey = idempotencyKey, HoldId = holdId, Provider = gateway.Provider,
            TotalAmount = rows.Sum(r => r.Price), ExpiresAt = DateTimeOffset.UtcNow.Add(ttl),
            Items = rows.Select(r => new OrderItem { SeatId = r.SeatId, Price = r.Price }).ToList(),
        };
        PaymentSession session;
        try { session = await gateway.CreatePaymentAsync(order.Id, order.TotalAmount, order.Currency, ReturnUrl(order.Id), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException) { TicketingMetrics.Payment("error"); throw; }
        order.PaymentRef = session.PaymentRef; order.PaymentUrl = session.PaymentUrl;
        db.Orders.Add(order);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            db.ChangeTracker.Clear();
            var winner = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.IdempotencyKey == idempotencyKey, ct);
            return winner is not null ? Reuse(winner, fanId)
                : Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.order.hold_already_used", "Утримання вже використано в іншому замовленні"));
        }
        if (!await holds.ExtendAsync(hold, ttl + TimeSpan.FromMinutes(1))) log.LogWarning("Утримання {HoldId} втрачено під час створення замовлення {OrderId}", holdId, order.Id);
        TicketingMetrics.OrdersCreated.Add(1);
        return Result<(OrderDto, bool)>.Success((ToDto(order), false));
    }

    private static Result<(OrderDto, bool)> Reuse(Order o, Guid fanId) =>
        o.FanId != fanId ? Result<(OrderDto, bool)>.Failure(Error.Conflict("ticketing.order.idempotency_key_conflict", "Ключ ідемпотентності вже використано іншим користувачем"))
            : Result<(OrderDto, bool)>.Success((ToDto(o), true));

    /// <summary>Перетворює замовлення на DTO.</summary>
    /// <param name="o">Замовлення.</param>
    public static OrderDto ToDto(Order o) => new(o.Id, o.Status, o.TotalAmount, o.Currency, o.ExpiresAt, o.Status == OrderStatus.PendingPayment ? o.PaymentUrl : null);

    private string ReturnUrl(Guid orderId) => $"{(cfg["FanWeb:BaseUrl"] ?? "http://localhost:5173").TrimEnd('/')}/orders/{orderId}";

    /// <summary>
    /// Обробляє зворотний виклик провайдера. Ідемпотентно: успіх на вже оплаченому замовленні нічого не змінює.
    /// Оплата прострочених місць, що встигли зайняти інші, завершується автоматичним поверненням коштів.
    /// </summary>
    /// <param name="cb">Розібраний виклик.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result> HandleCallbackAsync(PaymentCallback cb, CancellationToken ct)
    {
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.PaymentRef == cb.PaymentRef, ct);
        if (order is null) return Result.Failure(Error.NotFound("ticketing.payment.unknown", "Платіж не знайдено"));
        TicketingMetrics.Payment(cb.Succeeded ? "success" : "failed");
        if (!cb.Succeeded)
        {
            if (await db.Orders.Where(o => o.Id == order.Id && o.Status == OrderStatus.PendingPayment).ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, OrderStatus.Cancelled), ct) == 1)
            {
                await ReleaseHoldAsync(order, ct);
                await seasons.CancelPendingAsync(order.Id, ct);
            }
            return Result.Success();
        }
        if (order.SeasonTicketProductId is not null) return await seasons.HandlePaymentAsync(order, ct);
        var evId = order.SaleEventId!.Value;
        var ev = await db.SaleEvents.AsNoTracking().FirstAsync(e => e.Id == evId, ct);
        var matchBlocked = ev.Status is SaleEventStatus.Postponed or SaleEventStatus.Cancelled;

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claimed = await db.Orders.Where(o => o.Id == order.Id && (o.Status == OrderStatus.PendingPayment || o.Status == OrderStatus.Expired))
            .ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, OrderStatus.Paid).SetProperty(o => o.PaidAt, DateTimeOffset.UtcNow), ct);
        if (claimed == 0) return Result.Success();
        if (matchBlocked) { await tx.RollbackAsync(ct); return await CompensateLatePaymentAsync(order, "Match" + ev.Status, ct); }

        var seatInfo = await HoldService.PricesAsync(db, evId, order.Items.Select(i => i.SeatId).ToList(), ct);
        var tickets = order.Items.Select(i => new Ticket { OrderId = order.Id, SaleEventId = evId, SeatId = i.SeatId, FanId = order.FanId, Price = i.Price }).ToList();
        db.Tickets.AddRange(tickets);
        var fan = await db.Fans.AsNoTracking().FirstOrDefaultAsync(f => f.Id == order.FanId, ct);
        var corr = Guid.NewGuid(); var now = DateTimeOffset.UtcNow;
        db.AddOutboxEvent(new TicketSold(Guid.CreateVersion7(), now, corr, order.Id, tickets.Select(t => t.Id).ToList(), evId, ev.MatchId,
            seatInfo.Select(s => s.SectorCode).Distinct().OrderBy(x => x).ToList(), order.TotalAmount,
            tickets.Select(t => new TicketLine(t.Id, seatInfo.First(x => x.SeatId == t.SeatId).SectorCode, t.Price)).ToList()));
        if (!string.IsNullOrWhiteSpace(fan?.Email))
            db.AddOutboxEvent(Notifier.Purchased(corr, fan, ev, order, tickets, seatInfo));
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return await CompensateLatePaymentAsync(order, "LatePayment", ct);
        }
        await ReleaseHoldAsync(order, ct);
        await queue.LeaveAsync(evId, order.FanId);
        await loyalty.OnOrderPaidAsync(order.FanId, order.Id, order.TotalAmount, ct);
        return Result.Success();
    }

    private async Task<Result> CompensateLatePaymentAsync(Order order, string reason, CancellationToken ct)
    {
        await db.Orders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(u => u.SetProperty(o => o.Status, OrderStatus.Cancelled), ct);
        var refund = new Refund { OrderId = order.Id, Amount = order.TotalAmount, Reason = reason, TicketIds = "" };
        db.Refunds.Add(refund);
        await db.SaveChangesAsync(ct);
        await refunds.RunAsync(refund, ct);
        return Result.Success();
    }

    /// <summary>Закриває прострочені замовлення (<c>PendingPayment → Expired</c>) і звільняє місця.</summary>
    /// <param name="now">Поточний час.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<int> ExpireAsync(DateTimeOffset now, CancellationToken ct)
    {
        var due = await db.Orders.AsNoTracking().Include(o => o.Items).Where(o => o.Status == OrderStatus.PendingPayment && o.ExpiresAt < now).Take(500).ToListAsync(ct);
        var n = 0;
        foreach (var o in due)
        {
            var rows = await db.Orders.Where(x => x.Id == o.Id && x.Status == OrderStatus.PendingPayment).ExecuteUpdateAsync(u => u.SetProperty(x => x.Status, OrderStatus.Expired), ct);
            if (rows == 1) { await ReleaseHoldAsync(o, ct); await seasons.CancelPendingAsync(o.Id, ct); n++; }
        }
        return n;
    }

    private async Task ReleaseHoldAsync(Order o, CancellationToken ct)
    {
        if (o.HoldId is null || o.SaleEventId is null) return;
        var h = await holds.GetAsync(o.HoldId.Value);
        if (h is null)
        {
            var seats = await db.Seats.AsNoTracking().Where(s => o.Items.Select(i => i.SeatId).Contains(s.Id)).Select(s => new HeldSeat(s.Id, s.SectorId)).ToListAsync(ct);
            h = new HoldInfo(o.HoldId.Value, o.FanId, o.SaleEventId!.Value, seats, DateTimeOffset.UtcNow);
        }
        await holds.ReleaseAsync(h);
    }
}
