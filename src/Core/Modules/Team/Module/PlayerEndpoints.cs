using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Notifications.Contracts;
using FootballClub.Core.Modules.Scouting.Contracts;
using FootballClub.IntegrationEvents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FootballClub.Core.Modules.Team;

/// <summary>Тіло запиту створення гравця.</summary>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="FirstNameEn">Ім'я латиницею.</param>
/// <param name="LastNameEn">Прізвище латиницею.</param>
/// <param name="BirthDate">Дата народження.</param>
/// <param name="Nationalities">Громадянства (≥ 1).</param>
/// <param name="PassportNo">Номер паспорта.</param>
/// <param name="Positions">Позиції.</param>
/// <param name="PreferredFoot">Провідна нога (<c>Left</c>, <c>Right</c>, <c>Both</c>).</param>
/// <param name="HeightCm">Зріст, см.</param>
/// <param name="WeightKg">Вага, кг.</param>
/// <param name="ShirtNumber">Ігровий номер.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="GuardianContact">Контакт опікуна (обов'язковий для неповнолітніх).</param>
public sealed record CreatePlayerRequest(string FirstName, string LastName, string FirstNameEn, string LastNameEn, DateOnly BirthDate,
    string[] Nationalities, string? PassportNo, string[]? Positions, string? PreferredFoot, int? HeightCm, int? WeightKg,
    int? ShirtNumber, Guid TeamId, string? GuardianContact);

/// <summary>Тіло запиту створення гравця з кандидата: решту полів беруть із кандидата.</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="FirstNameEn">Ім'я латиницею.</param>
/// <param name="LastNameEn">Прізвище латиницею.</param>
/// <param name="PassportNo">Номер паспорта.</param>
/// <param name="PreferredFoot">Провідна нога.</param>
/// <param name="HeightCm">Зріст, см.</param>
/// <param name="WeightKg">Вага, кг.</param>
/// <param name="ShirtNumber">Ігровий номер.</param>
/// <param name="GuardianContact">Контакт опікуна.</param>
public sealed record CreateFromCandidateRequest(Guid TeamId, string FirstNameEn, string LastNameEn, string? PassportNo, string? PreferredFoot,
    int? HeightCm, int? WeightKg, int? ShirtNumber, string? GuardianContact);

/// <summary>Тіло запиту часткового оновлення гравця; передаються лише змінювані поля, <c>version</c> — обов'язкове.</summary>
/// <param name="Version">Версія, на основі якої виконано редагування (оптимістичне блокування).</param>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="FirstNameEn">Ім'я латиницею.</param>
/// <param name="LastNameEn">Прізвище латиницею.</param>
/// <param name="Nationalities">Громадянства.</param>
/// <param name="PassportNo">Номер паспорта.</param>
/// <param name="Positions">Позиції.</param>
/// <param name="PreferredFoot">Провідна нога.</param>
/// <param name="HeightCm">Зріст.</param>
/// <param name="WeightKg">Вага.</param>
/// <param name="ShirtNumber">Ігровий номер.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="GuardianContact">Контакт опікуна.</param>
/// <param name="PhotoObjectKey">Ключ фото.</param>
/// <param name="Status">Новий статус (<c>Active</c>, <c>OnLoan</c>).</param>
public sealed record PatchPlayerRequest(uint? Version, string? FirstName, string? LastName, string? FirstNameEn, string? LastNameEn,
    string[]? Nationalities, string? PassportNo, string[]? Positions, string? PreferredFoot, int? HeightCm, int? WeightKg, int? ShirtNumber,
    Guid? TeamId, string? GuardianContact, string? PhotoObjectKey, PlayerStatus? Status);

/// <summary>Гравець у відповіді API; чутливі поля заповнені лише для дозволених ролей.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="FirstNameEn">Ім'я латиницею.</param>
/// <param name="LastNameEn">Прізвище латиницею.</param>
/// <param name="BirthDate">Дата народження.</param>
/// <param name="IsMinor">Чи неповнолітній.</param>
/// <param name="Nationalities">Громадянства.</param>
/// <param name="Positions">Позиції.</param>
/// <param name="PreferredFoot">Провідна нога.</param>
/// <param name="HeightCm">Зріст.</param>
/// <param name="WeightKg">Вага.</param>
/// <param name="ShirtNumber">Ігровий номер.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="Status">Статус.</param>
/// <param name="PhotoObjectKey">Ключ фото.</param>
/// <param name="PassportNo">Паспорт (лише Admin, Legal, HR).</param>
/// <param name="GuardianContact">Контакт опікуна (лише Admin, Legal, HR).</param>
/// <param name="Version">Версія для оптимістичного блокування.</param>
public sealed record PlayerDto(Guid Id, string FirstName, string LastName, string FirstNameEn, string LastNameEn, DateOnly BirthDate,
    bool IsMinor, string[] Nationalities, string[] Positions, string? PreferredFoot, int? HeightCm, int? WeightKg, int? ShirtNumber,
    Guid TeamId, PlayerStatus Status, string? PhotoObjectKey, string? PassportNo, string? GuardianContact, uint Version);

/// <summary>Ендпоїнти гравців.</summary>
public static class PlayerEndpoints
{
    /// <summary>Зіставляє гравця з DTO з урахуванням прав на чутливі поля.</summary>
    /// <param name="p">Гравець.</param>
    /// <param name="roles">Ролі користувача.</param>
    public static PlayerDto ToDto(Player p, IReadOnlyCollection<string> roles)
    {
        var sensitive = roles.Any(r => TeamAccess.PlayerSensitive.Contains(r));
        return new PlayerDto(p.Id, p.FirstName, p.LastName, p.FirstNameEn, p.LastNameEn, p.BirthDate,
            p.IsMinor(DateOnly.FromDateTime(DateTime.UtcNow)), p.Nationalities, p.Positions, p.PreferredFoot, p.HeightCm, p.WeightKg,
            p.ShirtNumber, p.TeamId, p.Status, p.PhotoObjectKey, sensitive ? p.PassportNo : null, sensitive ? p.GuardianContact : null, p.Version);
    }

    private static Error? Validate(string firstName, string lastName, string firstNameEn, string lastNameEn, DateOnly birth,
        string[] nationalities, string? foot, int? height, int? weight, int? shirt, bool minorNeedsGuardian, string? guardian)
    {
        if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName)) return Error.Validation("team.player.name_required", "Ім'я та прізвище обов'язкові");
        if (string.IsNullOrWhiteSpace(firstNameEn) || string.IsNullOrWhiteSpace(lastNameEn)) return Error.Validation("team.player.name_en_required", "Ім'я та прізвище латиницею обов'язкові");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        if (birth >= today || birth.AddYears(5) > today) return Error.Validation("team.player.birth_date_invalid", "Некоректна дата народження");
        if (nationalities is null || nationalities.Length == 0 || nationalities.Any(string.IsNullOrWhiteSpace)) return Error.Validation("team.player.nationality_required", "Потрібне хоча б одне громадянство");
        if (foot is not null && foot is not ("Left" or "Right" or "Both")) return Error.Validation("team.player.foot_invalid", "Провідна нога: Left, Right або Both");
        if (height is < 100 or > 230) return Error.Validation("team.player.height_invalid", "Некоректний зріст");
        if (weight is < 30 or > 150) return Error.Validation("team.player.weight_invalid", "Некоректна вага");
        if (shirt is < 1 or > 99) return Error.Validation("team.player.shirt_number_invalid", "Номер має бути від 1 до 99");
        if (minorNeedsGuardian && string.IsNullOrWhiteSpace(guardian)) return Error.Validation("team.player.guardian_required", "Для неповнолітнього потрібен контакт опікуна");
        return null;
    }

    private static async Task<Error?> CheckTeamAndShirtAsync(TeamDbContext db, Guid teamId, int? shirt, Guid? exceptPlayer, CancellationToken ct)
    {
        if (!await db.Teams.AnyAsync(t => t.Id == teamId, ct)) return Error.Unprocessable("team.team_not_found", "Команду не знайдено");
        if (shirt is not null && await db.Players.AnyAsync(p => p.TeamId == teamId && p.ShirtNumber == shirt && p.Id != exceptPlayer
                && p.Status != PlayerStatus.Archived && p.Status != PlayerStatus.Anonymized, ct))
            return Error.Conflict("team.player.shirt_number_taken", "Номер уже зайнятий у команді");
        return null;
    }

    /// <summary>Дублікат = те саме прізвище + дата народження + хоча б одне спільне громадянство.</summary>
    private static async Task<Error?> CheckDuplicateAsync(TeamDbContext db, ICandidateDirectory candidates, string lastName, DateOnly birth,
        string[] nationalities, Guid? candidateToIgnore, CancellationToken ct)
    {
        var same = await db.Players.AsNoTracking()
            .Where(p => p.BirthDate == birth && p.LastName.ToLower() == lastName.ToLower()).ToListAsync(ct);
        var dup = same.FirstOrDefault(p => p.Nationalities.Intersect(nationalities, StringComparer.OrdinalIgnoreCase).Any());
        if (dup is not null)
            return Error.Conflict("team.player.duplicate", "Гравець із такими даними вже існує", new Dictionary<string, object?> { ["existingPlayerId"] = dup.Id });
        var cand = await candidates.FindDuplicateAsync(lastName, birth, nationalities, ct);
        if (cand is not null && cand != candidateToIgnore)
            return Error.Conflict("team.player.duplicate_candidate", "Існує кандидат із такими даними: створіть гравця з кандидата",
                new Dictionary<string, object?> { ["candidateId"] = cand });
        return null;
    }

    /// <summary>Сповіщає медиків (завдання на первинний огляд) і тренерський штаб про нового гравця; помилка сповіщення не скасовує створення.</summary>
    private static async Task NotifyNewPlayerAsync(TeamDbContext db, INotificationSender sender, ILogger log, Player p, CancellationToken ct)
    {
        try
        {
            var staff = await db.Staff.AsNoTracking().Where(s => s.UserId != null && s.TeamIds.Contains(p.TeamId)).ToListAsync(ct);
            foreach (var s in staff)
            {
                var key = s.Department switch
                {
                    "Medical" => "notification.initial_examination_task",
                    "Coaching" => "notification.player_registered",
                    _ => null,
                };
                if (key is null) continue;
                await sender.SendAsync(s.UserId!.Value, key, new { playerId = p.Id, name = $"{p.LastName} {p.FirstName}", teamId = p.TeamId }, ct);
            }
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Не вдалося створити сповіщення про нового гравця {PlayerId}", p.Id);
        }
    }

    private static IResult Concurrency() =>
        ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть"));

    /// <summary>Підключає ендпоїнти <c>/api/v1/players</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapPlayerEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/players");

        g.MapGet("", async (HttpContext http, TeamDbContext db, Guid? teamId, PlayerStatus? status, string? q, int? page, int? pageSize, CancellationToken ct) =>
        {
            var roles = http.User.RolesOf();
            var query = db.Players.AsNoTracking().AsQueryable();
            if (TeamAccess.Scope(roles, http.User.TeamsOf()) is { } scope) query = query.Where(p => scope.Contains(p.TeamId));
            if (teamId is not null) query = query.Where(p => p.TeamId == teamId);
            query = status is not null ? query.Where(p => p.Status == status)
                : query.Where(p => p.Status != PlayerStatus.Archived && p.Status != PlayerStatus.Anonymized);
            if (!string.IsNullOrWhiteSpace(q))
            {
                var like = $"%{q.Trim()}%";
                query = query.Where(p => EF.Functions.ILike(p.LastName, like) || EF.Functions.ILike(p.FirstName, like)
                    || EF.Functions.ILike(p.LastNameEn, like) || EF.Functions.ILike(p.FirstNameEn, like));
            }
            var (pg, ps) = ApiResults.Normalize(page, pageSize);
            var total = await query.CountAsync(ct);
            var rows = await query.OrderBy(p => p.LastName).ThenBy(p => p.FirstName).Skip((pg - 1) * ps).Take(ps).ToListAsync(ct);
            return Results.Ok(new PagedResult<PlayerDto>(rows.Select(p => ToDto(p, roles)).ToList(), pg, ps, total));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.PlayerRead));

        g.MapGet("{id:guid}", async (Guid id, HttpContext http, TeamDbContext db, CancellationToken ct) =>
        {
            var roles = http.User.RolesOf();
            var p = await db.Players.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            var scope = TeamAccess.Scope(roles, http.User.TeamsOf());
            return p is null || (scope is not null && !scope.Contains(p.TeamId))
                ? ApiResults.Problem(Error.NotFound("team.player.not_found", "Гравця не знайдено"))
                : Results.Ok(ToDto(p, roles));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.PlayerRead));

        g.MapPost("", async (CreatePlayerRequest r, TeamDbContext db, ICandidateDirectory candidates, INotificationSender sender,
            ILoggerFactory lf, HttpContext http, CancellationToken ct) =>
        {
            var nat = (r.Nationalities ?? []).Select(n => n.Trim()).ToArray();
            var minor = r.BirthDate.AddYears(18) > DateOnly.FromDateTime(DateTime.UtcNow);
            var err = Validate(r.FirstName, r.LastName, r.FirstNameEn, r.LastNameEn, r.BirthDate, nat, r.PreferredFoot, r.HeightCm, r.WeightKg,
                          r.ShirtNumber, minor, r.GuardianContact)
                      ?? await CheckTeamAndShirtAsync(db, r.TeamId, r.ShirtNumber, null, ct)
                      ?? await CheckDuplicateAsync(db, candidates, r.LastName.Trim(), r.BirthDate, nat, null, ct);
            if (err is not null) return ApiResults.Problem(err);
            var p = new Player(r.FirstName.Trim(), r.LastName.Trim(), r.FirstNameEn.Trim(), r.LastNameEn.Trim(), r.BirthDate, nat, r.PassportNo,
                r.Positions ?? [], r.PreferredFoot, r.HeightCm, r.WeightKg, r.ShirtNumber, r.TeamId, r.GuardianContact);
            db.Players.Add(p);
            await db.SaveChangesAsync(ct);
            await NotifyNewPlayerAsync(db, sender, lf.CreateLogger("Team.Players"), p, ct);
            return Results.Created($"/api/v1/players/{p.Id}", ToDto(p, http.User.RolesOf()));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.PlayerWrite));

        g.MapPost("from-candidate/{candidateId:guid}", async (Guid candidateId, CreateFromCandidateRequest r, TeamDbContext db, ICandidateDirectory candidates,
            INotificationSender sender, ILoggerFactory lf, HttpContext http, CancellationToken ct) =>
        {
            var c = await candidates.GetAsync(candidateId, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("scouting.candidate_not_found", "Кандидата не знайдено"));
            var nat = c.Nationalities.ToArray();
            var minor = c.BirthDate.AddYears(18) > DateOnly.FromDateTime(DateTime.UtcNow);
            var err = Validate(c.FirstName, c.LastName, r.FirstNameEn, r.LastNameEn, c.BirthDate, nat, r.PreferredFoot, r.HeightCm, r.WeightKg,
                          r.ShirtNumber, minor, r.GuardianContact)
                      ?? await CheckTeamAndShirtAsync(db, r.TeamId, r.ShirtNumber, null, ct)
                      ?? await CheckDuplicateAsync(db, candidates, c.LastName, c.BirthDate, nat, candidateId, ct);
            if (err is not null) return ApiResults.Problem(err);
            var p = new Player(c.FirstName, c.LastName, r.FirstNameEn.Trim(), r.LastNameEn.Trim(), c.BirthDate, nat, r.PassportNo,
                c.Positions.ToArray(), r.PreferredFoot, r.HeightCm, r.WeightKg, r.ShirtNumber, r.TeamId, r.GuardianContact);
            db.Players.Add(p);
            await db.SaveChangesAsync(ct);
            await candidates.MarkConvertedAsync(candidateId, p.Id, ct);
            await NotifyNewPlayerAsync(db, sender, lf.CreateLogger("Team.Players"), p, ct);
            return Results.Created($"/api/v1/players/{p.Id}", ToDto(p, http.User.RolesOf()));
        }).RequireAuthorization(p => p.RequireRole(Roles.Legal, Roles.SportingDirector));

        g.MapPatch("{id:guid}", async (Guid id, PatchPlayerRequest r, TeamDbContext db, ICurrentUser user, HttpContext http, CancellationToken ct) =>
        {
            if (r.Version is null) return ApiResults.Problem(Error.Validation("common.version_required", "Потрібне поле version"));
            var roles = http.User.RolesOf();
            var p = await db.Players.FirstOrDefaultAsync(x => x.Id == id, ct);
            var scope = TeamAccess.Scope(roles, http.User.TeamsOf());
            if (p is null || (scope is not null && !scope.Contains(p.TeamId))) return ApiResults.Problem(Error.NotFound("team.player.not_found", "Гравця не знайдено"));
            if (p.Status is PlayerStatus.Archived or PlayerStatus.Anonymized)
                return ApiResults.Problem(Error.Unprocessable("team.player.archived", "Архівованого гравця не можна редагувати"));

            var full = roles.Any(x => TeamAccess.PlayerWrite.Contains(x));
            var coachOnly = r with { Version = null, Positions = null, ShirtNumber = null };
            var touchesRestricted = coachOnly != new PatchPlayerRequest(null, null, null, null, null, null, null, null, null, null, null, null, null, null, null, null);
            if (!full && (!roles.Contains(Roles.Coach) || touchesRestricted))
                return ApiResults.Problem(Error.Forbidden("team.player.field_forbidden", "Немає прав редагувати вказані поля"));

            if (r.FirstName is not null) p.FirstName = r.FirstName.Trim();
            if (r.LastName is not null) p.LastName = r.LastName.Trim();
            if (r.FirstNameEn is not null) p.FirstNameEn = r.FirstNameEn.Trim();
            if (r.LastNameEn is not null) p.LastNameEn = r.LastNameEn.Trim();
            if (r.Nationalities is not null) p.Nationalities = r.Nationalities;
            if (r.PassportNo is not null) p.PassportNo = r.PassportNo;
            if (r.Positions is not null) p.Positions = r.Positions;
            if (r.PreferredFoot is not null) p.PreferredFoot = r.PreferredFoot;
            if (r.HeightCm is not null) p.HeightCm = r.HeightCm;
            if (r.WeightKg is not null) p.WeightKg = r.WeightKg;
            if (r.ShirtNumber is not null) p.ShirtNumber = r.ShirtNumber;
            if (r.TeamId is not null) p.TeamId = r.TeamId.Value;
            if (r.GuardianContact is not null) p.GuardianContact = r.GuardianContact;
            if (r.PhotoObjectKey is not null) p.PhotoObjectKey = r.PhotoObjectKey;
            var wasPending = p.Status == PlayerStatus.PendingRegistration;
            if (r.Status is not null && r.Status != p.Status)
            {
                var res = p.ChangeStatus(r.Status.Value);
                if (res.IsFailure) return ApiResults.Problem(res.Error!);
            }
            var err = Validate(p.FirstName, p.LastName, p.FirstNameEn, p.LastNameEn, p.BirthDate, p.Nationalities, p.PreferredFoot, p.HeightCm,
                p.WeightKg, p.ShirtNumber, p.IsMinor(DateOnly.FromDateTime(DateTime.UtcNow)), p.GuardianContact)
                ?? await CheckTeamAndShirtAsync(db, p.TeamId, p.ShirtNumber, p.Id, ct);
            if (err is not null) return ApiResults.Problem(err);
            db.Entry(p).Property(x => x.Version).OriginalValue = r.Version.Value;
            if (wasPending && p.Status == PlayerStatus.Active)
                db.AddOutboxEvent(new PlayerRegistered(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.NewGuid(), p.Id, p.TeamId));
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Concurrency(); }
            await db.Entry(p).ReloadAsync(ct);
            return Results.Ok(ToDto(p, roles));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.PlayerRead));

        g.MapPost("{id:guid}/archive", async (Guid id, TeamDbContext db, CancellationToken ct) =>
        {
            var p = await db.Players.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (p is null) return ApiResults.Problem(Error.NotFound("team.player.not_found", "Гравця не знайдено"));
            var res = p.Archive();
            if (res.IsFailure) return ApiResults.Problem(res.Error!);
            db.AddOutboxEvent(new PlayerArchived(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.NewGuid(), p.Id));
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Concurrency(); }
            return Results.NoContent();
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.PlayerWrite));

        return app;
    }
}
