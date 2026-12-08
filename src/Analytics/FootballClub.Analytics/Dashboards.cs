using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Analytics;

/// <summary>Ендпоїнти аналітичних панелей. Executive отримує лише агрегати без ідентифікаторів гравців.</summary>
public static class DashboardEndpoints
{
    private static readonly string[] Operational =
        [Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector, Roles.Legal, Roles.Finance, Roles.TicketManager, Roles.Marketing];

    /// <summary>Лише Executive (без жодної операційної ролі) — відповідь без ідентифікаторів.</summary>
    private static bool IsExec(ClaimsPrincipal u) => u.RolesOf().Contains(Roles.Executive) && !u.RolesOf().Any(Operational.Contains);

    /// <summary>Чи обмежено користувача власними командами (Coach/Medical/SportsScience).</summary>
    private static bool Scoped(ClaimsPrincipal u) => !u.RolesOf().Any(r => r is Roles.Admin or Roles.SportingDirector or Roles.Executive);

    /// <summary>Мапить <c>/api/v1/analytics/dashboards/*</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapDashboardEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/analytics/dashboards");

        g.MapGet("squad-readiness", async (Guid? teamId, HttpContext http, AnalyticsDb db, CancellationToken ct) =>
        {
            var u = http.User; var mine = u.TeamsOf();
            if (teamId is { } t && Scoped(u) && !mine.Contains(t))
                return ApiResults.Problem(Error.Forbidden("analytics.team.forbidden", "Команда недоступна"));
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var q = db.SquadReadiness.AsNoTracking().Where(r => r.Date == today);
            if (teamId is { } tid) q = q.Where(r => r.TeamId == tid); else if (Scoped(u)) q = q.Where(r => mine.Contains(r.TeamId));
            var rows = await q.ToListAsync(ct);
            var counts = new { cleared = rows.Sum(r => r.Cleared), limited = rows.Sum(r => r.Limited), individual = rows.Sum(r => r.Individual), notCleared = rows.Sum(r => r.NotCleared) };
            if (IsExec(u)) return Results.Ok(new { date = today, counts, players = (object?)null });
            var ids = rows.Select(r => r.TeamId).ToList();
            var players = await db.Players.AsNoTracking().Where(p => p.Active && ids.Contains(p.TeamId))
                .OrderBy(p => p.TeamId).ThenBy(p => p.PlayerId).Select(p => new { p.PlayerId, p.TeamId, p.Status }).ToListAsync(ct);
            return Results.Ok(new { date = today, counts, players });
        }).RequireAuthorization(Policies.AnalyticsSquad);

        g.MapGet("injuries", async (string? season, HttpContext http, AnalyticsDb db, CancellationToken ct) =>
        {
            var u = http.User; var s = season ?? ProjectionHandlers.SeasonOf(DateTimeOffset.UtcNow);
            var q = db.Injuries.AsNoTracking().Where(i => i.Season == s);
            if (Scoped(u)) { var mine = u.TeamsOf(); q = q.Where(i => db.Players.Any(p => p.PlayerId == i.PlayerId && mine.Contains(p.TeamId))); }
            var rows = await q.ToListAsync(ct);
            if (IsExec(u)) return Results.Ok(new { season = s, totalDays = rows.Sum(r => r.Days), players = rows.Count, items = (object?)null });
            return Results.Ok(new { season = s, totalDays = rows.Sum(r => r.Days), players = rows.Count,
                items = (object?)rows.OrderByDescending(r => r.Days).Select(r => new { r.PlayerId, r.Days }).ToList() });
        }).RequireAuthorization(Policies.AnalyticsInjuries);

        g.MapGet("contract-costs", async (string? season, AnalyticsDb db, CancellationToken ct) =>
        {
            var s = season ?? ProjectionHandlers.SeasonOf(DateTimeOffset.UtcNow);
            var from = new DateOnly(int.Parse(s[..4]), 7, 1); var to = from.AddYears(1);
            var rows = await db.ContractCosts.AsNoTracking().Where(c => c.Period >= from && c.Period < to)
                .OrderBy(c => c.Period).ThenBy(c => c.PartyType).ToListAsync(ct);
            return Results.Ok(new
            {
                season = s,
                items = rows.Select(r => new { r.Period, r.PartyType, r.Currency, r.Amount, r.Contracts }),
                totals = rows.GroupBy(r => r.Currency).Select(x => new { currency = x.Key, amount = x.Sum(r => r.Amount) }),
            });
        }).RequireAuthorization(Policies.AnalyticsContractCosts);

        g.MapGet("ticket-sales", async (Guid? matchId, AnalyticsDb db, CancellationToken ct) =>
        {
            var q = db.TicketSales.AsNoTracking().AsQueryable();
            if (matchId is { } m) q = q.Where(x => x.MatchId == m);
            var rows = await q.ToListAsync(ct);
            var mids = rows.Select(r => r.MatchId).Distinct().ToList();
            var matches = await db.Matches.AsNoTracking().Where(x => mids.Contains(x.MatchId)).ToDictionaryAsync(x => x.MatchId, ct);
            return Results.Ok(new
            {
                tickets = rows.Sum(r => r.Tickets), revenue = rows.Sum(r => r.Revenue),
                items = rows.OrderBy(r => r.MatchId).ThenBy(r => r.SectorCode)
                    .Select(r => new { r.MatchId, opponent = matches.GetValueOrDefault(r.MatchId)?.Opponent, sector = r.SectorCode, r.Tickets, r.Revenue }),
            });
        }).RequireAuthorization(Policies.AnalyticsTickets);

        g.MapGet("attendance", async (string? season, AnalyticsDb db, CancellationToken ct) =>
        {
            var s = season ?? ProjectionHandlers.SeasonOf(DateTimeOffset.UtcNow);
            var from = new DateTimeOffset(int.Parse(s[..4]), 7, 1, 0, 0, 0, TimeSpan.Zero); var to = from.AddYears(1);
            var matches = await db.Matches.AsNoTracking().Where(m => m.KickoffAt >= from && m.KickoffAt < to && m.Venue == "Home").OrderBy(m => m.KickoffAt).ToListAsync(ct);
            var ids = matches.Select(m => m.MatchId).ToList();
            var scanned = await db.Attendance.AsNoTracking().Where(a => ids.Contains(a.MatchId)).GroupBy(a => a.MatchId)
                .Select(x => new { x.Key, N = x.Sum(a => a.Scanned) }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
            var sold = await db.TicketSales.AsNoTracking().Where(a => ids.Contains(a.MatchId)).GroupBy(a => a.MatchId)
                .Select(x => new { x.Key, N = x.Sum(a => a.Tickets) }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
            return Results.Ok(new { season = s, items = matches.Select(m => new { m.MatchId, m.Opponent, m.KickoffAt, m.Status, sold = sold.GetValueOrDefault(m.MatchId), scanned = scanned.GetValueOrDefault(m.MatchId) }) });
        }).RequireAuthorization(Policies.AnalyticsAttendance);

        g.MapGet("membership", async (AnalyticsDb db, CancellationToken ct) =>
        {
            var by = await db.Memberships.AsNoTracking().Where(m => m.Active).GroupBy(m => m.Tier)
                .Select(x => new { tier = x.Key, members = x.Count() }).ToListAsync(ct);
            return Results.Ok(new { members = by.Sum(x => x.members), byTier = by });
        }).RequireAuthorization(Policies.AnalyticsMembership);
    }
}
