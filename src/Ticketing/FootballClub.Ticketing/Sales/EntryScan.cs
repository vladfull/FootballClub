using System.Diagnostics;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.Venue;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing.Sales;

/// <summary>Результат сканування на вході.</summary>
public enum ScanResult
{
    /// <summary>Квиток дійсний — вхід дозволено.</summary>
    Accepted,
    /// <summary>Квиток уже використано.</summary>
    Duplicate,
    /// <summary>Квиток недійсний (невідомий токен, повернений, на перенесений/скасований матч тощо).</summary>
    Invalid
}

/// <summary>Журнал сканувань (таблиця <c>entry_scans</c>).</summary>
public sealed class EntryScan
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Квиток (<c>null</c> для невідомого токена).</summary>
    public Guid? TicketId { get; set; }
    /// <summary>Подія продажу (якщо квиток знайдено).</summary>
    public Guid? SaleEventId { get; set; }
    /// <summary>Турнікет/вхід.</summary>
    public string Gate { get; set; } = "";
    /// <summary>Результат.</summary>
    public ScanResult Result { get; set; }
    /// <summary>Причина відмови (<c>unknown_token</c>, <c>not_active</c>, <c>match_not_on</c>).</summary>
    public string? Reason { get; set; }
    /// <summary>Час сканування.</summary>
    public DateTimeOffset ScannedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Тіло запиту сканування.</summary>
/// <param name="QrToken">Токен із QR-коду.</param>
/// <param name="Gate">Назва/номер входу.</param>
public sealed record ScanRequest(string? QrToken, string? Gate);

/// <summary>Відповідь турнікету.</summary>
/// <param name="Result">Результат.</param>
/// <param name="Reason">Причина відмови.</param>
/// <param name="Sector">Сектор (для допущених і дублікатів).</param>
/// <param name="Row">Ряд.</param>
/// <param name="Seat">Місце.</param>
public sealed record ScanResponse(ScanResult Result, string? Reason, string? Sector, int? Row, int? Seat);

/// <summary>Точка розширення: нарахування балів за відвідування (етап M6).</summary>
public interface IAttendanceHook
{
    /// <summary>Викликається після успішного входу.</summary>
    /// <param name="fanId">Власник квитка.</param>
    /// <param name="ticketId">Квиток.</param>
    /// <param name="ct">Токен скасування.</param>
    Task OnEntryAsync(Guid fanId, Guid ticketId, CancellationToken ct = default);
}

/// <summary>Заглушка до M6.</summary>
public sealed class NoAttendanceHook : IAttendanceHook
{
    /// <inheritdoc />
    public Task OnEntryAsync(Guid fanId, Guid ticketId, CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>Сканування квитків на вході: один атомарний <c>UPDATE</c> гарантує єдиний <c>Accepted</c> на квиток.</summary>
public sealed class EntryService(TicketingDb db, IAttendanceHook attendance)
{
    /// <summary>Перевіряє квиток і, якщо він чинний, позначає використаним.</summary>
    /// <param name="qrToken">Токен.</param>
    /// <param name="gate">Вхід.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<ScanResponse> ScanAsync(string qrToken, string gate, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var info = await (from t in db.Tickets.AsNoTracking() where t.QrToken == qrToken
                          join e in db.SaleEvents on t.SaleEventId equals e.Id
                          join s in db.Seats on t.SeatId equals s.Id join c in db.Sectors on s.SectorId equals c.Id
                          select new { t.Id, t.FanId, t.Status, t.SaleEventId, e.MatchId, EventStatus = e.Status, Sector = c.Code, s.Row, s.Number }).FirstOrDefaultAsync(ct);
        if (info is null) return await LogAsync(null, null, gate, ScanResult.Invalid, "unknown_token", null, null, ct);
        var place = (info.Sector, info.Row, info.Number);
        if (info.EventStatus is SaleEventStatus.Postponed or SaleEventStatus.Cancelled)
            return await LogAsync(info.Id, info.SaleEventId, gate, ScanResult.Invalid, "match_not_on", place, null, ct);
        if (info.Status == TicketStatus.Used) return await LogAsync(info.Id, info.SaleEventId, gate, ScanResult.Duplicate, null, place, null, ct);
        var rows = await db.Tickets.Where(t => t.Id == info.Id && t.Status == TicketStatus.Active)
            .ExecuteUpdateAsync(u => u.SetProperty(t => t.Status, TicketStatus.Used).SetProperty(t => t.UsedAt, now), ct);
        if (rows == 0)
        {
            var current = await db.Tickets.AsNoTracking().Where(t => t.Id == info.Id).Select(t => t.Status).FirstAsync(ct);
            return current == TicketStatus.Used
                ? await LogAsync(info.Id, info.SaleEventId, gate, ScanResult.Duplicate, null, place, null, ct)
                : await LogAsync(info.Id, info.SaleEventId, gate, ScanResult.Invalid, "not_active", place, null, ct);
        }
        var ev = new EntryScanned(Guid.CreateVersion7(), now, Guid.NewGuid(), info.MatchId, info.Sector, now);
        var res = await LogAsync(info.Id, info.SaleEventId, gate, ScanResult.Accepted, null, place, ev, ct);
        await attendance.OnEntryAsync(info.FanId, info.Id, ct);
        return res;
    }

    private async Task<ScanResponse> LogAsync(Guid? ticket, Guid? saleEvent, string gate, ScanResult result, string? reason,
        (string Sector, int Row, int Number)? place, EntryScanned? ev, CancellationToken ct)
    {
        db.Set<EntryScan>().Add(new EntryScan { TicketId = ticket, SaleEventId = saleEvent, Gate = gate, Result = result, Reason = reason });
        if (ev is not null) db.AddOutboxEvent(ev);
        await db.SaveChangesAsync(ct);
        return new ScanResponse(result, reason, place?.Sector, place?.Row, place?.Number);
    }
}

/// <summary>Показники продажу події для менеджера.</summary>
/// <param name="SaleEventId">Подія.</param>
/// <param name="SaleLimit">Ліміт продажу.</param>
/// <param name="Sold">Продано квитків (чинні, використані, очікують рішення).</param>
/// <param name="Held">Зараз утримується.</param>
/// <param name="Revenue">Надходження, UAH (оплачені замовлення мінус повернення).</param>
/// <param name="FillPercent">Заповнення відносно ліміту, %.</param>
/// <param name="Scanned">Кількість успішних сканувань на вході.</param>
/// <param name="Sectors">Продаж за секторами.</param>
public sealed record SaleStats(Guid SaleEventId, int SaleLimit, int Sold, long Held, decimal Revenue, double FillPercent, int Scanned, IReadOnlyList<SectorStats> Sectors);

/// <summary>Продаж сектора.</summary>
/// <param name="Code">Код сектора.</param>
/// <param name="Capacity">Місць у секторі.</param>
/// <param name="Sold">Продано.</param>
/// <param name="Revenue">Надходження, UAH.</param>
public sealed record SectorStats(string Code, int Capacity, int Sold, decimal Revenue);

/// <summary>Вболівальник у списку менеджера.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Email">Пошта.</param>
/// <param name="DisplayName">Ім'я.</param>
/// <param name="Tickets">Кількість чинних квитків.</param>
/// <param name="Spent">Сплачено, UAH.</param>
public sealed record FanRow(Guid Id, string? Email, string? DisplayName, int Tickets, decimal Spent);

/// <summary>Ендпоїнти сканування та моніторингу продажу.</summary>
public static class EntryEndpoints
{
    /// <summary>Мапить ендпоїнти під <c>/api/v1/ticketing</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapEntryEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/ticketing");

        g.MapPost("entry/scan", async (ScanRequest r, EntryService svc, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.QrToken) || r.QrToken.Length > 64) return ApiResults.Problem(Error.Validation("ticketing.entry.invalid_token", "Потрібен qrToken (до 64 символів)"));
            if (string.IsNullOrWhiteSpace(r.Gate) || r.Gate.Length > 50) return ApiResults.Problem(Error.Validation("ticketing.entry.gate_required", "Потрібен gate (до 50 символів)"));
            return Results.Ok(await svc.ScanAsync(r.QrToken.Trim(), r.Gate.Trim(), ct));
        }).RequireAuthorization(Policies.Gates);

        var admin = g.MapGroup("").RequireAuthorization(Policies.TicketingAdmin);

        admin.MapGet("sale-events/{id:guid}/stats", async (Guid id, TicketingDb db, ISeatHoldStore holds, CancellationToken ct) =>
        {
            var ev = await db.SaleEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id, ct);
            if (ev is null) return ApiResults.Problem(Error.NotFound("ticketing.sale_event.not_found", "Подію продажу не знайдено"));
            var live = Ticket.Occupying;
            var sold = await (from t in db.Tickets.AsNoTracking() where t.SaleEventId == id && live.Contains(t.Status)
                              join s in db.Seats on t.SeatId equals s.Id join c in db.Sectors on s.SectorId equals c.Id
                              group t by c.Code into grp select new { Code = grp.Key, N = grp.Count(), Rev = grp.Sum(x => x.Price) }).ToListAsync(ct);
            var sectors = await (from ss in db.SaleSectors.AsNoTracking() where ss.SaleEventId == id
                                 join c in db.Sectors on ss.SectorId equals c.Id orderby c.Code
                                 select new { c.Code, Cap = db.Seats.Count(x => x.SectorId == c.Id) }).ToListAsync(ct);
            var rows = sectors.Select(s => new SectorStats(s.Code, s.Cap, sold.FirstOrDefault(x => x.Code == s.Code)?.N ?? 0, sold.FirstOrDefault(x => x.Code == s.Code)?.Rev ?? 0)).ToList();
            var total = rows.Sum(r => r.Sold);
            var paid = await db.Orders.Where(o => o.SaleEventId == id && (o.Status == OrderStatus.Paid || o.Status == OrderStatus.PartiallyRefunded || o.Status == OrderStatus.Refunded)).SumAsync(o => (decimal?)o.TotalAmount, ct) ?? 0;
            var refunded = await (from r in db.Refunds join o in db.Orders on r.OrderId equals o.Id where o.SaleEventId == id && r.Status == "Done" select (decimal?)r.Amount).SumAsync(ct) ?? 0;
            var scanned = await db.Set<EntryScan>().CountAsync(x => x.SaleEventId == id && x.Result == ScanResult.Accepted, ct);
            return Results.Ok(new SaleStats(id, ev.SaleLimit, total, await holds.HeldTotalAsync(id), paid - refunded,
                ev.SaleLimit == 0 ? 0 : Math.Round(100.0 * total / ev.SaleLimit, 1), scanned, rows));
        });

        admin.MapGet("fans", async (string? q, int? page, int? pageSize, TicketingDb db, CancellationToken ct) =>
        {
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var query = db.Fans.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = $"%{q.Trim().Replace("%", "\\%")}%";
                query = query.Where(f => EF.Functions.ILike(f.Email ?? "", like) || EF.Functions.ILike(f.DisplayName ?? "", like));
            }
            var total = await query.CountAsync(ct);
            var items = await query.OrderBy(f => f.Email).Skip((p - 1) * ps).Take(ps)
                .Select(f => new FanRow(f.Id, f.Email, f.DisplayName,
                    db.Tickets.Count(t => t.FanId == f.Id && (t.Status == TicketStatus.Active || t.Status == TicketStatus.Used || t.Status == TicketStatus.PendingDecision)),
                    db.Orders.Where(o => o.FanId == f.Id && o.Status == OrderStatus.Paid).Sum(o => (decimal?)o.TotalAmount) ?? 0)).ToListAsync(ct);
            return Results.Ok(new PagedResult<FanRow>(items, p, ps, total));
        });
    }
}
