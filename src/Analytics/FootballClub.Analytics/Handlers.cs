using FootballClub.BuildingBlocks.Messaging;
using FootballClub.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Analytics;

/// <summary>
/// Побудова проєкцій з інтеграційних подій. Обробники ідемпотентні: upsert за ключем або перерахунок з первинних рядків,
/// тому повторна доставка й повне відтворення (replay) потоку подій дають той самий результат. Analytics не читає чужих БД.
/// </summary>
/// <param name="db">Контекст Analytics.</param>
public sealed class ProjectionHandlers(AnalyticsDb db) :
    IIntegrationEventHandler<MatchScheduled>, IIntegrationEventHandler<MatchRescheduled>, IIntegrationEventHandler<MatchPostponed>,
    IIntegrationEventHandler<MatchCancelled>, IIntegrationEventHandler<MatchPlayed>,
    IIntegrationEventHandler<PlayerRegistered>, IIntegrationEventHandler<PlayerArchived>, IIntegrationEventHandler<ClearanceChanged>,
    IIntegrationEventHandler<ContractAccrued>, IIntegrationEventHandler<TicketSold>, IIntegrationEventHandler<TicketRefunded>,
    IIntegrationEventHandler<EntryScanned>, IIntegrationEventHandler<MembershipChanged>
{
    /// <summary>Сезон за датою: починається 1 липня (<c>2026/27</c>).</summary>
    /// <param name="d">Момент.</param>
    public static string SeasonOf(DateTimeOffset d) =>
        d.Month >= 7 ? $"{d.Year}/{(d.Year + 1) % 100:00}" : $"{d.Year - 1}/{d.Year % 100:00}";

    private async Task<MatchRow> MatchAsync(Guid id, CancellationToken ct) =>
        await db.Matches.FindAsync([id], ct) is { } m ? m : db.Matches.Add(new MatchRow { MatchId = id }).Entity;

    /// <inheritdoc />
    public async Task HandleAsync(MatchScheduled e, CancellationToken ct)
    {
        var m = await MatchAsync(e.MatchId, ct);
        m.Competition = e.Competition; m.Opponent = e.Opponent; m.KickoffAt = e.KickoffAt; m.Venue = e.Venue;
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(MatchRescheduled e, CancellationToken ct)
    {
        var m = await MatchAsync(e.MatchId, ct); m.KickoffAt = e.NewKickoffAt; await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(MatchPostponed e, CancellationToken ct)
    {
        var m = await MatchAsync(e.MatchId, ct); m.Status = "Postponed"; if (e.NewKickoffAt is { } k) m.KickoffAt = k;
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(MatchCancelled e, CancellationToken ct)
    {
        var m = await MatchAsync(e.MatchId, ct); m.Status = "Cancelled"; await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(MatchPlayed e, CancellationToken ct)
    {
        var m = await MatchAsync(e.MatchId, ct); m.Status = "Played"; await db.SaveChangesAsync(ct);
    }

    private async Task<PlayerState> PlayerAsync(Guid id, Guid teamId, CancellationToken ct) =>
        await db.Players.FindAsync([id], ct) is { } p ? p : db.Players.Add(new PlayerState { PlayerId = id, TeamId = teamId }).Entity;

    /// <inheritdoc />
    public async Task HandleAsync(PlayerRegistered e, CancellationToken ct)
    {
        var p = await PlayerAsync(e.PlayerId, e.TeamId, ct); p.TeamId = e.TeamId; p.Active = true;
        await db.SaveChangesAsync(ct);
        await RecomputeReadinessAsync(e.TeamId, ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(PlayerArchived e, CancellationToken ct)
    {
        var p = await db.Players.FindAsync([e.PlayerId], ct);
        if (p is null) return;
        p.Active = false; await db.SaveChangesAsync(ct);
        await RecomputeReadinessAsync(p.TeamId, ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(ClearanceChanged e, CancellationToken ct)
    {
        if (!await db.ClearanceHistory.AnyAsync(h => h.EventId == e.EventId, ct))
            db.ClearanceHistory.Add(new ClearanceHistory { EventId = e.EventId, PlayerId = e.PlayerId, Status = e.Status, At = e.OccurredAt });
        await db.SaveChangesAsync(ct);
        var p = await PlayerAsync(e.PlayerId, e.TeamId, ct);
        var last = await db.ClearanceHistory.Where(h => h.PlayerId == e.PlayerId).OrderByDescending(h => h.At).FirstAsync(ct);
        p.Status = last.Status; p.TeamId = e.TeamId;
        await db.SaveChangesAsync(ct);
        await RecomputeReadinessAsync(p.TeamId, ct);
        await RecomputeInjuriesAsync(e.PlayerId, ct);
    }

    private async Task RecomputeReadinessAsync(Guid teamId, CancellationToken ct)
    {
        var rows = await db.Players.AsNoTracking().Where(p => p.TeamId == teamId && p.Active)
            .GroupBy(p => p.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        int N(string s) => rows.FirstOrDefault(r => r.Key == s)?.N ?? 0;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var row = await db.SquadReadiness.FindAsync([today, teamId], ct)
                  ?? db.SquadReadiness.Add(new SquadReadinessDaily { Date = today, TeamId = teamId }).Entity;
        row.Cleared = N("Cleared"); row.Limited = N("LimitedClearance"); row.Individual = N("IndividualTraining"); row.NotCleared = N("NotCleared");
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Перераховує закриті періоди <c>NotCleared</c> гравця за історією (безпечно для replay).</summary>
    private async Task RecomputeInjuriesAsync(Guid playerId, CancellationToken ct)
    {
        var hist = await db.ClearanceHistory.AsNoTracking().Where(h => h.PlayerId == playerId).OrderBy(h => h.At).ToListAsync(ct);
        var days = new Dictionary<string, int>();
        for (var i = 0; i < hist.Count - 1; i++)
        {
            if (hist[i].Status != "NotCleared") continue;
            var d = Math.Max(1, (int)Math.Ceiling((hist[i + 1].At - hist[i].At).TotalDays));
            var s = SeasonOf(hist[i].At);
            days[s] = days.GetValueOrDefault(s) + d;
        }
        db.Injuries.RemoveRange(await db.Injuries.Where(x => x.PlayerId == playerId).ToListAsync(ct));
        foreach (var (s, d) in days) db.Injuries.Add(new InjuryDays { PlayerId = playerId, Season = s, Days = d });
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(ContractAccrued e, CancellationToken ct)
    {
        var row = await db.Accruals.FindAsync([e.ContractId, e.Period], ct)
                  ?? db.Accruals.Add(new ContractAccrualRow { ContractId = e.ContractId, Period = e.Period }).Entity;
        row.PartyType = e.PartyType; row.Amount = e.Amount; row.Currency = e.Currency;
        await db.SaveChangesAsync(ct);
        var list = await db.Accruals.AsNoTracking().Where(a => a.Period == e.Period && a.PartyType == e.PartyType && a.Currency == e.Currency).ToListAsync(ct);
        var m = await db.ContractCosts.FindAsync([e.Period, e.PartyType, e.Currency], ct)
                ?? db.ContractCosts.Add(new ContractCostsMonthly { Period = e.Period, PartyType = e.PartyType, Currency = e.Currency }).Entity;
        m.Amount = list.Sum(a => a.Amount); m.Contracts = list.Count;
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(TicketSold e, CancellationToken ct)
    {
        var lines = e.Lines ?? e.TicketIds.Select(id => new TicketLine(id, e.SectorCodes.Count == 1 ? e.SectorCodes[0] : "?",
            e.TicketIds.Count == 0 ? 0 : e.Amount / e.TicketIds.Count)).ToList();
        var ids = lines.Select(l => l.TicketId).ToList();
        var existing = (await db.SoldTickets.Where(t => ids.Contains(t.TicketId)).Select(t => t.TicketId).ToListAsync(ct)).ToHashSet();
        foreach (var l in lines.Where(l => !existing.Contains(l.TicketId)))
            db.SoldTickets.Add(new SoldTicket { TicketId = l.TicketId, MatchId = e.MatchId, SectorCode = l.SectorCode, Price = l.Price });
        await db.SaveChangesAsync(ct);
        await RecomputeSalesAsync(e.MatchId, ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(TicketRefunded e, CancellationToken ct)
    {
        var rows = await db.SoldTickets.Where(t => e.TicketIds.Contains(t.TicketId)).ToListAsync(ct);
        foreach (var r in rows) r.Refunded = true;
        await db.SaveChangesAsync(ct);
        foreach (var m in rows.Select(r => r.MatchId).Distinct()) await RecomputeSalesAsync(m, ct);
    }

    private async Task RecomputeSalesAsync(Guid matchId, CancellationToken ct)
    {
        var agg = await db.SoldTickets.AsNoTracking().Where(t => t.MatchId == matchId && !t.Refunded)
            .GroupBy(t => t.SectorCode).Select(g => new { Sector = g.Key, N = g.Count(), Rev = g.Sum(t => t.Price) }).ToListAsync(ct);
        var cur = await db.TicketSales.Where(x => x.MatchId == matchId).ToListAsync(ct);
        foreach (var c in cur.Where(c => agg.All(a => a.Sector != c.SectorCode))) { c.Tickets = 0; c.Revenue = 0; }
        foreach (var a in agg)
        {
            var row = cur.FirstOrDefault(c => c.SectorCode == a.Sector)
                      ?? db.TicketSales.Add(new TicketSalesByMatchSector { MatchId = matchId, SectorCode = a.Sector }).Entity;
            row.Tickets = a.N; row.Revenue = a.Rev;
        }
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(EntryScanned e, CancellationToken ct)
    {
        if (!await db.EntryScans.AnyAsync(s => s.EventId == e.EventId, ct))
            db.EntryScans.Add(new EntryScanRow { EventId = e.EventId, MatchId = e.MatchId, SectorCode = e.SectorCode });
        await db.SaveChangesAsync(ct);
        var cnt = await db.EntryScans.CountAsync(s => s.MatchId == e.MatchId && s.SectorCode == e.SectorCode, ct);
        var row = await db.Attendance.FindAsync([e.MatchId, e.SectorCode], ct)
                  ?? db.Attendance.Add(new AttendanceByMatch { MatchId = e.MatchId, SectorCode = e.SectorCode }).Entity;
        row.Scanned = cnt;
        await db.SaveChangesAsync(ct);
    }

    /// <inheritdoc />
    public async Task HandleAsync(MembershipChanged e, CancellationToken ct)
    {
        var row = await db.Memberships.FindAsync([e.FanId], ct) ?? db.Memberships.Add(new MembershipRow { FanId = e.FanId }).Entity;
        row.Active = e.IsActive; if (e.Tier is not null) row.Tier = e.Tier;
        await db.SaveChangesAsync(ct);
    }
}
