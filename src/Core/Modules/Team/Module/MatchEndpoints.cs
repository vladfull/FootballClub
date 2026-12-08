using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Team;

/// <summary>Тіло запиту створення матчу.</summary>
/// <param name="Competition">Змагання.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Час початку.</param>
/// <param name="Venue">Місце проведення.</param>
public sealed record CreateMatchRequest(string Competition, string Opponent, DateTimeOffset KickoffAt, MatchVenue Venue);

/// <summary>Тіло запиту редагування матчу; <c>kickoffAt</c> змінює час (подія <c>core.match.rescheduled</c>).</summary>
/// <param name="Version">Версія для оптимістичного блокування.</param>
/// <param name="Competition">Змагання.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Новий час початку.</param>
/// <param name="Venue">Місце проведення.</param>
public sealed record PatchMatchRequest(uint? Version, string? Competition, string? Opponent, DateTimeOffset? KickoffAt, MatchVenue? Venue);

/// <summary>Тіло запиту перенесення матчу.</summary>
/// <param name="NewKickoffAt">Нова дата (може бути невідомою).</param>
/// <param name="Reason">Причина (обов'язкова).</param>
public sealed record PostponeRequest(DateTimeOffset? NewKickoffAt, string Reason);

/// <summary>Тіло запиту з причиною (призупинення, скасування, відновлення).</summary>
/// <param name="Reason">Причина.</param>
public sealed record ReasonRequest(string? Reason);

/// <summary>Тіло запиту внесення результату матчу.</summary>
/// <param name="Result">Результат, напр. <c>2:1</c>.</param>
public sealed record ResultRequest(string Result);

/// <summary>Матч у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Competition">Змагання.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Час початку.</param>
/// <param name="Venue">Місце.</param>
/// <param name="Status">Статус.</param>
/// <param name="PostponedTo">Нова дата після перенесення.</param>
/// <param name="Result">Результат.</param>
/// <param name="Version">Версія.</param>
public sealed record MatchDto(Guid Id, string Competition, string Opponent, DateTimeOffset KickoffAt, MatchVenue Venue, MatchStatus Status,
    DateTimeOffset? PostponedTo, string? Result, uint Version);

/// <summary>Ендпоїнти матчів; події публікуються через outbox у транзакції зміни.</summary>
public static class MatchEndpoints
{
    private static MatchDto ToDto(Match m) => new(m.Id, m.Competition, m.Opponent, m.KickoffAt, m.Venue, m.Status, m.PostponedTo, m.Score, m.Version);

    private static Guid Corr() => Guid.NewGuid();

    private static IResult NotFound() => ApiResults.Problem(Error.NotFound("team.match.not_found", "Матч не знайдено"));

    private static Error? Required(string? reason) =>
        string.IsNullOrWhiteSpace(reason) ? Error.Validation("team.match.reason_required", "Потрібна причина") : null;

    /// <summary>Спільний обробник переходу стану: знаходить матч, виконує дію, записує подію в outbox, зберігає.</summary>
    private static async Task<IResult> Transition(Guid id, uint? version, TeamDbContext db, CancellationToken ct,
        Func<Match, Result> action, Func<Match, IntegrationEvent> evt)
    {
        var m = await db.Matches.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (m is null) return NotFound();
        if (version is not null) db.Entry(m).Property(x => x.Version).OriginalValue = version.Value;
        var r = action(m);
        if (r.IsFailure) return ApiResults.Problem(r.Error!);
        db.AddOutboxEvent(evt(m));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем")); }
        await db.Entry(m).ReloadAsync(ct);
        return Results.Ok(ToDto(m));
    }

    /// <summary>Підключає ендпоїнти <c>/api/v1/matches</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapMatchEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/matches");

        g.MapGet("", async (TeamDbContext db, DateTimeOffset? from, DateTimeOffset? to, MatchStatus? status, int? page, int? pageSize, CancellationToken ct) =>
        {
            var q = db.Matches.AsNoTracking().AsQueryable();
            if (from is not null) q = q.Where(m => m.KickoffAt >= from);
            if (to is not null) q = q.Where(m => m.KickoffAt <= to);
            if (status is not null) q = q.Where(m => m.Status == status);
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderBy(m => m.KickoffAt).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            return Results.Ok(new PagedResult<MatchDto>(rows.Select(ToDto).ToList(), p, ps, total));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.MatchRead));

        g.MapGet("{id:guid}", async (Guid id, TeamDbContext db, CancellationToken ct) =>
            await db.Matches.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, ct) is { } m ? Results.Ok(ToDto(m)) : NotFound())
            .RequireAuthorization(p => p.RequireRole(TeamAccess.MatchRead));

        g.MapPost("", async (CreateMatchRequest r, TeamDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Competition) || string.IsNullOrWhiteSpace(r.Opponent))
                return ApiResults.Problem(Error.Validation("team.match.fields_required", "Змагання й суперник обов'язкові"));
            var m = new Match(r.Competition.Trim(), r.Opponent.Trim(), r.KickoffAt, r.Venue);
            db.Matches.Add(m);
            db.AddOutboxEvent(new MatchScheduled(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Corr(), m.Id, m.Competition, m.Opponent, m.KickoffAt, m.Venue.ToString()));
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/matches/{m.Id}", ToDto(m));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.MatchWrite));

        g.MapPatch("{id:guid}", async (Guid id, PatchMatchRequest r, TeamDbContext db, CancellationToken ct) =>
        {
            if (r.Version is null) return ApiResults.Problem(Error.Validation("common.version_required", "Потрібне поле version"));
            var m = await db.Matches.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return NotFound();
            if (m.Status is MatchStatus.Played or MatchStatus.Cancelled)
                return ApiResults.Problem(Error.Unprocessable("team.match.invalid_transition", "Завершений матч не редагується"));
            db.Entry(m).Property(x => x.Version).OriginalValue = r.Version.Value;
            if (r.Competition is not null) m.Competition = r.Competition.Trim();
            if (r.Opponent is not null) m.Opponent = r.Opponent.Trim();
            if (r.Venue is not null) m.Venue = r.Venue.Value;
            if (r.KickoffAt is not null && r.KickoffAt != m.KickoffAt)
            {
                var old = m.KickoffAt;
                var res = m.Reschedule(r.KickoffAt.Value);
                if (res.IsFailure) return ApiResults.Problem(res.Error!);
                db.AddOutboxEvent(new MatchRescheduled(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Corr(), m.Id, old, m.KickoffAt));
            }
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем")); }
            await db.Entry(m).ReloadAsync(ct);
            return Results.Ok(ToDto(m));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.MatchWrite));

        g.MapPost("{id:guid}/postpone", async (Guid id, PostponeRequest r, TeamDbContext db, CancellationToken ct) =>
            Required(r.Reason) is { } e ? ApiResults.Problem(e)
            : await Transition(id, null, db, ct, m => m.Postpone(r.NewKickoffAt),
                m => new MatchPostponed(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Corr(), m.Id, r.Reason, m.PostponedTo)))
            .RequireAuthorization(p => p.RequireRole(TeamAccess.MatchLifecycle));

        g.MapPost("{id:guid}/suspend", async (Guid id, ReasonRequest? r, TeamDbContext db, CancellationToken ct) =>
            Required(r?.Reason) is { } e ? ApiResults.Problem(e)
            : await Transition(id, null, db, ct, m => m.Suspend(),
                m => new MatchSuspended(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Corr(), m.Id, r!.Reason!)))
            .RequireAuthorization(p => p.RequireRole(TeamAccess.MatchLifecycle));

        g.MapPost("{id:guid}/resume", async (Guid id, ReasonRequest? r, TeamDbContext db, CancellationToken ct) =>
            await Transition(id, null, db, ct, m => m.Resume(),
                m => new MatchResumed(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Corr(), m.Id, r?.Reason)))
            .RequireAuthorization(p => p.RequireRole(TeamAccess.MatchLifecycle));

        g.MapPost("{id:guid}/cancel", async (Guid id, ReasonRequest? r, TeamDbContext db, CancellationToken ct) =>
            Required(r?.Reason) is { } e ? ApiResults.Problem(e)
            : await Transition(id, null, db, ct, m => m.Cancel(),
                m => new MatchCancelled(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Corr(), m.Id, r!.Reason!)))
            .RequireAuthorization(p => p.RequireRole(TeamAccess.MatchLifecycle));

        g.MapPost("{id:guid}/result", async (Guid id, ResultRequest r, TeamDbContext db, CancellationToken ct) =>
            string.IsNullOrWhiteSpace(r.Result) ? ApiResults.Problem(Error.Validation("team.match.result_required", "Потрібен результат"))
            : await Transition(id, null, db, ct, m => m.Play(r.Result.Trim()),
                m => new MatchPlayed(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Corr(), m.Id, r.Result.Trim())))
            .RequireAuthorization(p => p.RequireRole(TeamAccess.MatchResult));

        return app;
    }
}
