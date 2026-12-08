using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Medical.Contracts;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Team;

/// <summary>Статус заявки на матч.</summary>
public enum SquadStatus
{
    /// <summary>Чернетка.</summary>
    Draft,
    /// <summary>Подана.</summary>
    Submitted,
    /// <summary>Потребує перегляду: допуск гравця зі складу змінився.</summary>
    NeedsReview
}

/// <summary>Роль гравця в заявці.</summary>
public enum SquadRole
{
    /// <summary>Основний склад.</summary>
    Starter,
    /// <summary>Запасний.</summary>
    Substitute
}

/// <summary>Заявка команди на матч (<c>team.match_squads</c>).</summary>
[Audited]
public sealed class MatchSquad : Entity<Guid>
{
    private MatchSquad() { }

    /// <summary>Створює порожню заявку-чернетку.</summary>
    /// <param name="matchId">Матч.</param>
    public MatchSquad(Guid matchId) { Id = Guid.CreateVersion7(); MatchId = matchId; Status = SquadStatus.Draft; }

    /// <summary>Матч (одна заявка на матч).</summary>
    public Guid MatchId { get; set; }
    /// <summary>Статус заявки.</summary>
    public SquadStatus Status { get; set; }
    /// <summary>Хто подав.</summary>
    public Guid? SubmittedBy { get; set; }
    /// <summary>Коли подано.</summary>
    public DateTimeOffset? SubmittedAt { get; set; }
    /// <summary>Гравці заявки.</summary>
    public List<MatchSquadPlayer> Players { get; set; } = [];
    /// <summary>Версія рядка (<c>xmin</c>).</summary>
    public uint Version { get; set; }
}

/// <summary>Гравець у заявці (<c>team.match_squad_players</c>).</summary>
public sealed class MatchSquadPlayer
{
    /// <summary>Заявка.</summary>
    public Guid SquadId { get; set; }
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Роль.</summary>
    public SquadRole Role { get; set; }
}

/// <summary>Реалізація <see cref="IPlayerDirectory"/> поверх таблиць Team.</summary>
/// <param name="db">Контекст модуля.</param>
internal sealed class PlayerDirectory(TeamDbContext db) : IPlayerDirectory
{
    private static PlayerBrief Brief(Player p) => new(p.Id, p.TeamId, $"{p.LastName} {p.FirstName}", p.Status.ToString());

    /// <inheritdoc />
    public async Task<PlayerBrief?> GetAsync(Guid playerId, CancellationToken ct) =>
        await db.Players.AsNoTracking().Where(p => p.Id == playerId).Select(p => Brief(p)).FirstOrDefaultAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PlayerBrief>> ListByTeamAsync(Guid teamId, CancellationToken ct) =>
        await db.Players.AsNoTracking().Where(p => p.TeamId == teamId && p.Status != PlayerStatus.Archived && p.Status != PlayerStatus.Anonymized)
            .OrderBy(p => p.LastName).Select(p => Brief(p)).ToListAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<PlayerBrief>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        await db.Players.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => Brief(p)).ToListAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyList<StaffBrief>> StaffAsync(string department, CancellationToken ct) =>
        await db.Staff.AsNoTracking().Where(s => s.Department == department)
            .Select(s => new StaffBrief(s.UserId, s.LastName + " " + s.FirstName, s.Position, s.Department, s.TeamIds)).ToListAsync(ct);

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, PlayerBrief>> ResolveExternalAsync(string provider, IReadOnlyCollection<string> externalIds, CancellationToken ct)
    {
        var rows = await db.ExternalIds.AsNoTracking().Where(x => x.Provider == provider && externalIds.Contains(x.ExternalId))
            .Join(db.Players.AsNoTracking(), x => x.PlayerId, p => p.Id, (x, p) => new { x.ExternalId, Player = p }).ToListAsync(ct);
        return rows.ToDictionary(r => r.ExternalId, r => Brief(r.Player));
    }
}

/// <summary>Реалізація <see cref="ISquadReviewService"/>: заявки на майбутні матчі з гравцем отримують <see cref="SquadStatus.NeedsReview"/>.</summary>
/// <param name="db">Контекст модуля.</param>
internal sealed class SquadReviewService(TeamDbContext db) : ISquadReviewService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<SquadReviewMark>> MarkNeedsReviewAsync(Guid playerId, CancellationToken ct)
    {
        var teamId = await db.Players.AsNoTracking().Where(p => p.Id == playerId).Select(p => (Guid?)p.TeamId).FirstOrDefaultAsync(ct);
        if (teamId is null) return [];
        var now = DateTimeOffset.UtcNow;
        var squads = await db.Squads.Where(s => s.Players.Any(p => p.PlayerId == playerId)
            && db.Matches.Any(m => m.Id == s.MatchId && m.KickoffAt > now && (m.Status == MatchStatus.Scheduled || m.Status == MatchStatus.Suspended)))
            .ToListAsync(ct);
        foreach (var s in squads) s.Status = SquadStatus.NeedsReview;
        await db.SaveChangesAsync(ct);
        return squads.Select(s => new SquadReviewMark(s.MatchId, s.Id, teamId.Value)).ToList();
    }
}

/// <summary>Гравець заявки у відповіді API.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="FullName">Прізвище та ім'я.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="Role">Роль.</param>
/// <param name="Clearance">Поточний статус допуску (без діагнозу).</param>
public sealed record SquadPlayerDto(Guid PlayerId, string FullName, Guid TeamId, SquadRole Role, ClearanceState Clearance);

/// <summary>Заявка на матч у відповіді API.</summary>
/// <param name="MatchId">Матч.</param>
/// <param name="Status">Статус.</param>
/// <param name="NeedsReview">Чи потребує перегляду.</param>
/// <param name="SubmittedAt">Коли подано.</param>
/// <param name="Players">Гравці.</param>
/// <param name="Version">Версія (0, якщо заявки ще немає).</param>
public sealed record SquadDto(Guid MatchId, SquadStatus Status, bool NeedsReview, DateTimeOffset? SubmittedAt, IReadOnlyList<SquadPlayerDto> Players, uint Version);

/// <summary>Елемент тіла запиту заявки.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="Role">Роль.</param>
public sealed record SquadPlayerInput(Guid PlayerId, SquadRole Role);

/// <summary>Тіло запиту збереження заявки.</summary>
/// <param name="Players">Повний список гравців заявки.</param>
/// <param name="Version">Версія заявки (оптимістичне блокування); 0 або відсутня для нової.</param>
public sealed record PutSquadRequest(SquadPlayerInput[] Players, uint? Version);

/// <summary>Ендпоїнти заявок на матч.</summary>
public static class SquadEndpoints
{
    /// <summary>Максимум гравців основного складу.</summary>
    public const int MaxStarters = 11;
    /// <summary>Максимум гравців у заявці.</summary>
    public const int MaxPlayers = 23;

    private static readonly string[] ReadRoles = [Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector];
    private static readonly string[] WriteRoles = [Roles.Coach];

    private static IResult MatchNotFound() => ApiResults.Problem(Error.NotFound("team.match.not_found", "Матч не знайдено"));

    private static async Task<SquadDto> ToDto(TeamDbContext db, IClearanceLookup lookup, Guid matchId, MatchSquad? s, CancellationToken ct)
    {
        if (s is null) return new SquadDto(matchId, SquadStatus.Draft, false, null, [], 0);
        var ids = s.Players.Select(p => p.PlayerId).ToList();
        var players = await db.Players.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var states = await lookup.GetStatesAsync(ids, ct);
        var list = s.Players.Where(p => players.ContainsKey(p.PlayerId)).Select(p =>
            new SquadPlayerDto(p.PlayerId, $"{players[p.PlayerId].LastName} {players[p.PlayerId].FirstName}", players[p.PlayerId].TeamId, p.Role, states[p.PlayerId]))
            .OrderBy(p => p.Role).ThenBy(p => p.FullName).ToList();
        return new SquadDto(matchId, s.Status, s.Status == SquadStatus.NeedsReview, s.SubmittedAt, list, s.Version);
    }

    /// <summary>Перевіряє, що в заявці немає гравців зі статусом <c>NotCleared</c>/<c>IndividualTraining</c>.</summary>
    private static async Task<IResult?> CheckCleared(IClearanceLookup lookup, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var states = await lookup.GetStatesAsync(ids, ct);
        var bad = states.Where(kv => kv.Value is ClearanceState.NotCleared or ClearanceState.IndividualTraining).Select(kv => kv.Key).ToList();
        return bad.Count == 0 ? null : ApiResults.Problem(new Error("team.squad.player_not_cleared", "До заявки не можна додати гравця без допуску",
            ErrorType.Unprocessable, new Dictionary<string, object?> { ["playerIds"] = bad }));
    }

    /// <summary>Підключає <c>GET/PUT /api/v1/matches/{id}/squad</c> і <c>POST .../squad/submit</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapSquadEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/matches/{id:guid}/squad");

        g.MapGet("", async (Guid id, TeamDbContext db, IClearanceLookup lookup, CancellationToken ct) =>
        {
            if (!await db.Matches.AnyAsync(m => m.Id == id, ct)) return MatchNotFound();
            var s = await db.Squads.Include(x => x.Players).AsNoTracking().FirstOrDefaultAsync(x => x.MatchId == id, ct);
            return Results.Ok(await ToDto(db, lookup, id, s, ct));
        }).RequireAuthorization(p => p.RequireRole(ReadRoles));

        g.MapPut("", async (Guid id, PutSquadRequest r, ClaimsPrincipal user, TeamDbContext db, IClearanceLookup lookup, CancellationToken ct) =>
        {
            var m = await db.Matches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return MatchNotFound();
            if (m.Status is not (MatchStatus.Scheduled or MatchStatus.Suspended))
                return ApiResults.Problem(Error.Unprocessable("team.squad.match_closed", "Заявку на цей матч змінювати не можна"));
            var input = r.Players ?? [];
            if (input.Select(p => p.PlayerId).Distinct().Count() != input.Length)
                return ApiResults.Problem(Error.Validation("team.squad.duplicate_player", "Гравець указаний двічі"));
            if (input.Length > MaxPlayers || input.Count(p => p.Role == SquadRole.Starter) > MaxStarters)
                return ApiResults.Problem(Error.Validation("team.squad.too_many_players", $"Не більше {MaxStarters} гравців основи та {MaxPlayers} у заявці"));
            var ids = input.Select(p => p.PlayerId).ToList();
            var found = await db.Players.AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
            if (found.Count != ids.Count || found.Any(p => p.Status is PlayerStatus.Archived or PlayerStatus.Anonymized or PlayerStatus.PendingRegistration))
                return ApiResults.Problem(Error.Validation("team.squad.player_invalid", "Гравця не знайдено або він недоступний для заявки"));
            var scope = TeamAccess.Scope(user.RolesOf(), user.TeamsOf());
            if (scope is not null && found.Any(p => !scope.Contains(p.TeamId)))
                return ApiResults.Problem(Error.Forbidden("team.squad.player_out_of_scope", "Гравець не належить до ваших команд"));
            if (await CheckCleared(lookup, ids, ct) is { } notCleared) return notCleared;

            var s = await db.Squads.Include(x => x.Players).FirstOrDefaultAsync(x => x.MatchId == id, ct);
            if (s is null) db.Squads.Add(s = new MatchSquad(id));
            else if (r.Version is { } v && v != 0) db.Entry(s).Property(x => x.Version).OriginalValue = v;
            s.Players.Clear();
            foreach (var p in input) s.Players.Add(new MatchSquadPlayer { SquadId = s.Id, PlayerId = p.PlayerId, Role = p.Role });
            s.Status = SquadStatus.Draft; s.SubmittedAt = null; s.SubmittedBy = null;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть")); }
            var fresh = await db.Squads.Include(x => x.Players).AsNoTracking().FirstAsync(x => x.Id == s.Id, ct);
            return Results.Ok(await ToDto(db, lookup, id, fresh, ct));
        }).RequireAuthorization(p => p.RequireRole(WriteRoles));

        g.MapPost("submit", async (Guid id, ClaimsPrincipal user, TeamDbContext db, IClearanceLookup lookup, CancellationToken ct) =>
        {
            var m = await db.Matches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return MatchNotFound();
            if (m.Status is not (MatchStatus.Scheduled or MatchStatus.Suspended))
                return ApiResults.Problem(Error.Unprocessable("team.squad.match_closed", "Заявку на цей матч змінювати не можна"));
            var s = await db.Squads.Include(x => x.Players).FirstOrDefaultAsync(x => x.MatchId == id, ct);
            if (s is null || s.Players.Count == 0) return ApiResults.Problem(Error.Unprocessable("team.squad.empty", "Заявка порожня"));
            if (await CheckCleared(lookup, s.Players.Select(p => p.PlayerId).ToList(), ct) is { } notCleared) return notCleared;
            s.Status = SquadStatus.Submitted; s.SubmittedAt = DateTimeOffset.UtcNow; s.SubmittedBy = user.UserIdOf();
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть")); }
            var fresh = await db.Squads.Include(x => x.Players).AsNoTracking().FirstAsync(x => x.Id == s.Id, ct);
            return Results.Ok(await ToDto(db, lookup, id, fresh, ct));
        }).RequireAuthorization(p => p.RequireRole(WriteRoles));

        return app;
    }
}
