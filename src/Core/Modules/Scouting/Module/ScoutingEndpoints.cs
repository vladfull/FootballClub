using System.Security.Claims;
using System.Text.Json;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Scouting;

/// <summary>Правила доступу до скаутингу.</summary>
public static class ScoutingAccess
{
    /// <summary>Читають кандидатів і звіти: Coach, SportsScience, Scout, SportingDirector, Legal.</summary>
    public static readonly string[] Read = [Roles.Coach, Roles.SportsScience, Roles.Scout, Roles.SportingDirector, Roles.Legal];
    /// <summary>Створюють кандидатів і звіти: Scout (редагує лише власні) і SportingDirector (усі).</summary>
    public static readonly string[] Write = [Roles.Scout, Roles.SportingDirector];
    /// <summary>Читають шорт-листи: Coach, Scout, SportingDirector, Legal.</summary>
    public static readonly string[] ShortlistRead = [Roles.Coach, Roles.Scout, Roles.SportingDirector, Roles.Legal];
    /// <summary>Керують шорт-листами: SportingDirector.</summary>
    public static readonly string[] ShortlistWrite = [Roles.SportingDirector];

    /// <summary>Чи має користувач право змінювати чужі записи (SportingDirector).</summary>
    /// <param name="u">Користувач.</param>
    public static bool IsDirector(ClaimsPrincipal u) => u.RolesOf().Contains(Roles.SportingDirector);
}

/// <summary>Кандидат у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="BirthDate">Дата народження.</param>
/// <param name="Nationalities">Громадянства.</param>
/// <param name="CurrentClub">Поточний клуб.</param>
/// <param name="Positions">Позиції.</param>
/// <param name="AgentContact">Контакт агента.</param>
/// <param name="MarketValueEstimate">Орієнтовна вартість.</param>
/// <param name="ConvertedPlayerId">Гравець, на якого перетворено.</param>
/// <param name="CreatedBy">Автор запису.</param>
/// <param name="ReportCount">Кількість звітів.</param>
/// <param name="AvgOverall">Середня загальна оцінка.</param>
/// <param name="Version">Версія.</param>
public sealed record CandidateDto(Guid Id, string FirstName, string LastName, DateOnly BirthDate, string[] Nationalities, string? CurrentClub, string[] Positions,
    string? AgentContact, decimal? MarketValueEstimate, Guid? ConvertedPlayerId, Guid CreatedBy, int ReportCount, double? AvgOverall, uint Version);

/// <summary>Тіло створення кандидата.</summary>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="BirthDate">Дата народження.</param>
/// <param name="Nationalities">Громадянства.</param>
/// <param name="CurrentClub">Поточний клуб.</param>
/// <param name="Positions">Позиції.</param>
/// <param name="AgentContact">Контакт агента.</param>
/// <param name="MarketValueEstimate">Орієнтовна вартість.</param>
public sealed record CreateCandidateRequest(string FirstName, string LastName, DateOnly BirthDate, string[]? Nationalities, string? CurrentClub, string[]? Positions,
    string? AgentContact, decimal? MarketValueEstimate);

/// <summary>Тіло зміни кандидата.</summary>
/// <param name="Version">Версія.</param>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="BirthDate">Дата народження.</param>
/// <param name="Nationalities">Громадянства.</param>
/// <param name="CurrentClub">Поточний клуб.</param>
/// <param name="Positions">Позиції.</param>
/// <param name="AgentContact">Контакт агента.</param>
/// <param name="MarketValueEstimate">Орієнтовна вартість.</param>
public sealed record PatchCandidateRequest(uint? Version, string? FirstName, string? LastName, DateOnly? BirthDate, string[]? Nationalities, string? CurrentClub,
    string[]? Positions, string? AgentContact, decimal? MarketValueEstimate);

/// <summary>Скаутський звіт у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="CandidateId">Кандидат.</param>
/// <param name="ScoutId">Скаут.</param>
/// <param name="MatchObserved">Матч.</param>
/// <param name="ObservedAt">Коли спостерігали.</param>
/// <param name="Ratings">Оцінки за критеріями.</param>
/// <param name="OverallRating">Загальна оцінка.</param>
/// <param name="PotentialRating">Потенціал.</param>
/// <param name="Recommendation">Рекомендація.</param>
/// <param name="Comment">Коментар.</param>
/// <param name="VideoLinks">Відео.</param>
/// <param name="ClientGeneratedId">Ідентифікатор клієнта.</param>
/// <param name="CreatedOffline">Створено офлайн.</param>
/// <param name="CreatedAt">Створено на сервері.</param>
/// <param name="Version">Версія.</param>
public sealed record ReportDto(Guid Id, Guid CandidateId, Guid ScoutId, string MatchObserved, DateTimeOffset ObservedAt, IReadOnlyDictionary<string, int> Ratings,
    int OverallRating, int PotentialRating, Recommendation Recommendation, string? Comment, string[] VideoLinks, Guid ClientGeneratedId, bool CreatedOffline,
    DateTimeOffset CreatedAt, uint Version);

/// <summary>Тіло створення звіту (<c>clientGeneratedId</c> обов'язковий).</summary>
/// <param name="ClientGeneratedId">Ідентифікатор, згенерований клієнтом.</param>
/// <param name="CandidateId">Кандидат.</param>
/// <param name="MatchObserved">Матч.</param>
/// <param name="ObservedAt">Коли спостерігали.</param>
/// <param name="Ratings">Оцінки за критеріями.</param>
/// <param name="OverallRating">Загальна оцінка.</param>
/// <param name="PotentialRating">Потенціал.</param>
/// <param name="Recommendation">Рекомендація.</param>
/// <param name="Comment">Коментар.</param>
/// <param name="VideoLinks">Відео.</param>
/// <param name="CreatedOffline">Чи створено офлайн.</param>
public sealed record CreateReportRequest(Guid ClientGeneratedId, Guid CandidateId, string MatchObserved, DateTimeOffset ObservedAt, Dictionary<string, int>? Ratings,
    int OverallRating, int PotentialRating, Recommendation Recommendation, string? Comment, string[]? VideoLinks, bool CreatedOffline);

/// <summary>Тіло зміни звіту.</summary>
/// <param name="Version">Версія.</param>
/// <param name="MatchObserved">Матч.</param>
/// <param name="ObservedAt">Коли спостерігали.</param>
/// <param name="Ratings">Оцінки.</param>
/// <param name="OverallRating">Загальна оцінка.</param>
/// <param name="PotentialRating">Потенціал.</param>
/// <param name="Recommendation">Рекомендація.</param>
/// <param name="Comment">Коментар.</param>
/// <param name="VideoLinks">Відео.</param>
public sealed record PatchReportRequest(uint? Version, string? MatchObserved, DateTimeOffset? ObservedAt, Dictionary<string, int>? Ratings, int? OverallRating,
    int? PotentialRating, Recommendation? Recommendation, string? Comment, string[]? VideoLinks);

/// <summary>Критерій оцінювання у відповіді API.</summary>
/// <param name="Key">Ключ.</param>
/// <param name="NameUk">Назва (uk).</param>
/// <param name="NameEn">Назва (en).</param>
/// <param name="PositionGroup">Група позицій.</param>
public sealed record CriterionDto(string Key, string NameUk, string NameEn, string? PositionGroup);

/// <summary>Шорт-лист у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Title">Назва.</param>
/// <param name="Position">Позиція.</param>
/// <param name="Season">Сезон.</param>
/// <param name="OwnerId">Власник.</param>
/// <param name="Version">Версія.</param>
/// <param name="Items">Кандидати.</param>
public sealed record ShortlistDto(Guid Id, string Title, string Position, string Season, Guid OwnerId, uint Version, IReadOnlyList<ShortlistItemDto>? Items);

/// <summary>Кандидат у шорт-листі.</summary>
/// <param name="CandidateId">Кандидат.</param>
/// <param name="Rank">Місце.</param>
/// <param name="Note">Нотатка.</param>
/// <param name="Name">Прізвище та ім'я.</param>
public sealed record ShortlistItemDto(Guid CandidateId, int Rank, string? Note, string? Name);

/// <summary>Тіло створення/зміни шорт-листа.</summary>
/// <param name="Title">Назва.</param>
/// <param name="Position">Позиція.</param>
/// <param name="Season">Сезон.</param>
public sealed record ShortlistRequest(string Title, string Position, string Season);

/// <summary>Тіло заміни складу шорт-листа.</summary>
/// <param name="Items">Кандидати з рангами.</param>
public sealed record PutShortlistItemsRequest(IReadOnlyList<ShortlistItemInput> Items);

/// <summary>Кандидат у запиті складу шорт-листа.</summary>
/// <param name="CandidateId">Кандидат.</param>
/// <param name="Rank">Місце.</param>
/// <param name="Note">Нотатка.</param>
public sealed record ShortlistItemInput(Guid CandidateId, int Rank, string? Note);

/// <summary>Середні оцінки кандидата для порівняння.</summary>
/// <param name="CandidateId">Кандидат.</param>
/// <param name="Name">Прізвище та ім'я.</param>
/// <param name="Reports">Кількість звітів.</param>
/// <param name="AvgOverall">Середня загальна оцінка.</param>
/// <param name="AvgPotential">Середній потенціал.</param>
/// <param name="Ratings">Середнє за критеріями (лише наявні).</param>
public sealed record CompareRowDto(Guid CandidateId, string Name, int Reports, double? AvgOverall, double? AvgPotential, IReadOnlyDictionary<string, double> Ratings);

/// <summary>Результат порівняння кандидатів.</summary>
/// <param name="Criteria">Критерії, за якими є оцінки хоча б в одного кандидата.</param>
/// <param name="Candidates">Кандидати.</param>
public sealed record CompareDto(IReadOnlyList<CriterionDto> Criteria, IReadOnlyList<CompareRowDto> Candidates);

/// <summary>Ендпоїнти скаутингу.</summary>
public static class ScoutingEndpoints
{
    private static IResult Forbidden(string code, string msg) => ApiResults.Problem(Error.Forbidden(code, msg));
    private static IResult Concurrency() => ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть"));

    private static CandidateDto ToDto(Candidate c, int reports, double? avg) => new(c.Id, c.FirstName, c.LastName, c.BirthDate, c.Nationalities, c.CurrentClub, c.Positions,
        c.AgentContact, c.MarketValueEstimate, c.ConvertedPlayerId, c.CreatedBy, reports, avg, c.Version);

    private static ReportDto ToDto(ScoutReport r) => new(r.Id, r.CandidateId, r.ScoutId, r.MatchObserved, r.ObservedAt, r.Ratings, r.OverallRating, r.PotentialRating,
        r.Recommendation, r.Comment, r.VideoLinks, r.ClientGeneratedId, r.CreatedOffline, r.CreatedAt, r.Version);

    private static Error? ValidateCandidate(string first, string last, DateOnly birth, string[] nat)
    {
        if (string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(last)) return Error.Validation("scouting.candidate.name_required", "Вкажіть ім'я та прізвище");
        if (birth > DateOnly.FromDateTime(DateTime.UtcNow) || birth.Year < 1950) return Error.Validation("scouting.candidate.birth_invalid", "Некоректна дата народження");
        if (nat.Length == 0) return Error.Validation("scouting.candidate.nationality_required", "Вкажіть щонайменше одне громадянство");
        return null;
    }

    private static async Task<Error?> ValidateReportAsync(ScoutingDbContext db, IReadOnlyDictionary<string, int> ratings, int overall, int potential, string match, string[] videos, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(match)) return Error.Validation("scouting.report.match_required", "Вкажіть матч, що спостерігався");
        if (overall is < 1 or > 10 || potential is < 1 or > 10) return Error.Validation("scouting.report.rating_range", "Оцінки мають бути від 1 до 10");
        if (ratings.Values.Any(v => v is < 1 or > 10)) return Error.Validation("scouting.report.rating_range", "Оцінки мають бути від 1 до 10");
        var keys = await db.Criteria.AsNoTracking().Where(c => c.Active).Select(c => c.Key).ToListAsync(ct);
        var unknown = ratings.Keys.Where(k => !keys.Contains(k)).ToList();
        if (unknown.Count > 0) return Error.Validation("scouting.report.criterion_unknown", "Невідомі критерії: " + string.Join(", ", unknown));
        if (videos.Any(v => !Uri.TryCreate(v, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")))
            return Error.Validation("scouting.report.video_invalid", "Посилання на відео мають бути http(s)");
        return null;
    }

    /// <summary>Підключає ендпоїнти кандидатів, звітів, критеріїв і шорт-листів.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapScoutingEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/candidates", async (ScoutingDbContext db, string? search, string? position, int? page, int? pageSize, CancellationToken ct) =>
        {
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var q = db.Candidates.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(search)) { var s = search.Trim().ToLower(); q = q.Where(c => c.LastName.ToLower().Contains(s) || c.FirstName.ToLower().Contains(s)); }
            if (!string.IsNullOrWhiteSpace(position)) q = q.Where(c => c.Positions.Contains(position));
            var total = await q.CountAsync(ct);
            var items = await q.OrderBy(c => c.LastName).ThenBy(c => c.FirstName).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            var ids = items.Select(c => c.Id).ToList();
            var stats = await db.Reports.AsNoTracking().Where(r => ids.Contains(r.CandidateId)).GroupBy(r => r.CandidateId)
                .Select(g => new { Id = g.Key, N = g.Count(), Avg = g.Average(r => (double)r.OverallRating) }).ToDictionaryAsync(x => x.Id, ct);
            return Results.Ok(new PagedResult<CandidateDto>(items.Select(c => ToDto(c, stats.TryGetValue(c.Id, out var s) ? s.N : 0, stats.TryGetValue(c.Id, out var s2) ? s2.Avg : null)).ToList(), p, ps, total));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Read));

        app.MapGet("/api/v1/candidates/{id:guid}", async (Guid id, ScoutingDbContext db, CancellationToken ct) =>
        {
            var c = await db.Candidates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("scouting.candidate_not_found", "Кандидата не знайдено"));
            var overall = await db.Reports.AsNoTracking().Where(r => r.CandidateId == id).Select(r => (int)r.OverallRating).ToListAsync(ct);
            return Results.Ok(ToDto(c, overall.Count, overall.Count == 0 ? null : overall.Average()));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Read));

        app.MapPost("/api/v1/candidates", async (CreateCandidateRequest r, ClaimsPrincipal u, ScoutingDbContext db, CancellationToken ct) =>
        {
            var nat = (r.Nationalities ?? []).Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
            if (ValidateCandidate(r.FirstName, r.LastName, r.BirthDate, nat) is { } err) return ApiResults.Problem(err);
            var c = new Candidate(r.FirstName.Trim(), r.LastName.Trim(), r.BirthDate, nat, (r.Positions ?? []).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray(), u.UserIdOf() ?? Guid.Empty)
            { CurrentClub = r.CurrentClub?.Trim(), AgentContact = r.AgentContact?.Trim(), MarketValueEstimate = r.MarketValueEstimate };
            db.Candidates.Add(c); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/candidates/{c.Id}", ToDto(c, 0, null));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Write));

        app.MapPatch("/api/v1/candidates/{id:guid}", async (Guid id, PatchCandidateRequest r, ClaimsPrincipal u, ScoutingDbContext db, CancellationToken ct) =>
        {
            var c = await db.Candidates.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("scouting.candidate_not_found", "Кандидата не знайдено"));
            if (!ScoutingAccess.IsDirector(u) && c.CreatedBy != u.UserIdOf()) return Forbidden("scouting.not_owner", "Скаут редагує лише власні записи");
            if (c.ConvertedPlayerId is not null) return ApiResults.Problem(Error.Unprocessable("scouting.candidate.converted", "Кандидата вже перетворено на гравця"));
            if (r.Version is { } v) db.Entry(c).Property(p => p.Version).OriginalValue = v;
            c.FirstName = r.FirstName?.Trim() ?? c.FirstName; c.LastName = r.LastName?.Trim() ?? c.LastName; c.BirthDate = r.BirthDate ?? c.BirthDate;
            if (r.Nationalities is not null) c.Nationalities = r.Nationalities.Select(x => x.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().ToArray();
            if (r.Positions is not null) c.Positions = r.Positions;
            if (r.CurrentClub is not null) c.CurrentClub = r.CurrentClub; if (r.AgentContact is not null) c.AgentContact = r.AgentContact;
            if (r.MarketValueEstimate is not null) c.MarketValueEstimate = r.MarketValueEstimate;
            if (ValidateCandidate(c.FirstName, c.LastName, c.BirthDate, c.Nationalities) is { } err) return ApiResults.Problem(err);
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Concurrency(); }
            return Results.Ok(ToDto(c, 0, null));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Write));

        app.MapDelete("/api/v1/candidates/{id:guid}", async (Guid id, ScoutingDbContext db, CancellationToken ct) =>
        {
            var c = await db.Candidates.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("scouting.candidate_not_found", "Кандидата не знайдено"));
            if (c.ConvertedPlayerId is not null || await db.Reports.AnyAsync(r => r.CandidateId == id, ct))
                return ApiResults.Problem(Error.Conflict("scouting.candidate.not_deletable", "Кандидата зі звітами або перетвореного на гравця видалити не можна"));
            db.Candidates.Remove(c); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistWrite));

        app.MapGet("/api/v1/rating-criteria", async (ScoutingDbContext db, string? positionGroup, CancellationToken ct) =>
        {
            var q = db.Criteria.AsNoTracking().Where(c => c.Active);
            if (!string.IsNullOrWhiteSpace(positionGroup)) q = q.Where(c => c.PositionGroup == null || c.PositionGroup == positionGroup);
            return Results.Ok((await q.OrderBy(c => c.PositionGroup != null).ThenBy(c => c.Key).ToListAsync(ct)).Select(c => new CriterionDto(c.Key, c.NameUk, c.NameEn, c.PositionGroup)).ToList());
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Read));

        app.MapGet("/api/v1/scout-reports", async (ScoutingDbContext db, Guid? candidateId, CancellationToken ct) =>
        {
            var q = db.Reports.AsNoTracking().AsQueryable();
            if (candidateId is { } cid) q = q.Where(r => r.CandidateId == cid);
            return Results.Ok((await q.OrderByDescending(r => r.ObservedAt).Take(200).ToListAsync(ct)).Select(ToDto).ToList());
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Read));

        app.MapGet("/api/v1/scout-reports/{id:guid}", async (Guid id, ScoutingDbContext db, CancellationToken ct) =>
            await db.Reports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct) is { } r ? Results.Ok(ToDto(r))
                : ApiResults.Problem(Error.NotFound("scouting.report_not_found", "Звіт не знайдено"))).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Read));

        app.MapPost("/api/v1/scout-reports", async (CreateReportRequest r, ClaimsPrincipal u, ScoutingDbContext db, CancellationToken ct) =>
        {
            if (r.ClientGeneratedId == Guid.Empty) return ApiResults.Problem(Error.Validation("scouting.report.client_id_required", "Потрібне поле clientGeneratedId"));
            var existing = await db.Reports.AsNoTracking().FirstOrDefaultAsync(x => x.ClientGeneratedId == r.ClientGeneratedId, ct);
            if (existing is not null) return Results.Ok(ToDto(existing));
            if (!await db.Candidates.AnyAsync(c => c.Id == r.CandidateId, ct)) return ApiResults.Problem(Error.NotFound("scouting.candidate_not_found", "Кандидата не знайдено"));
            var ratings = r.Ratings ?? [];
            if (await ValidateReportAsync(db, ratings, r.OverallRating, r.PotentialRating, r.MatchObserved, r.VideoLinks ?? [], ct) is { } err) return ApiResults.Problem(err);
            var rep = new ScoutReport(r.CandidateId, u.UserIdOf() ?? Guid.Empty, r.ClientGeneratedId)
            {
                MatchObserved = r.MatchObserved.Trim(), ObservedAt = r.ObservedAt, RatingsJson = JsonSerializer.Serialize(ratings), OverallRating = r.OverallRating,
                PotentialRating = r.PotentialRating, Recommendation = r.Recommendation, Comment = r.Comment?.Trim(), VideoLinks = r.VideoLinks ?? [], CreatedOffline = r.CreatedOffline,
            };
            db.Reports.Add(rep);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException)
            {
                db.ChangeTracker.Clear();
                var winner = await db.Reports.AsNoTracking().FirstOrDefaultAsync(x => x.ClientGeneratedId == r.ClientGeneratedId, ct);
                if (winner is null) throw;
                return Results.Ok(ToDto(winner));
            }
            return Results.Created($"/api/v1/scout-reports/{rep.Id}", ToDto(rep));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Write));

        app.MapPatch("/api/v1/scout-reports/{id:guid}", async (Guid id, PatchReportRequest r, ClaimsPrincipal u, ScoutingDbContext db, CancellationToken ct) =>
        {
            var rep = await db.Reports.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (rep is null) return ApiResults.Problem(Error.NotFound("scouting.report_not_found", "Звіт не знайдено"));
            if (!ScoutingAccess.IsDirector(u) && rep.ScoutId != u.UserIdOf()) return Forbidden("scouting.not_owner", "Скаут редагує лише власні записи");
            if (r.Version is { } v) db.Entry(rep).Property(p => p.Version).OriginalValue = v;
            var ratings = r.Ratings ?? rep.Ratings;
            var overall = r.OverallRating ?? rep.OverallRating; var potential = r.PotentialRating ?? rep.PotentialRating; var match = r.MatchObserved ?? rep.MatchObserved;
            if (await ValidateReportAsync(db, ratings, overall, potential, match, r.VideoLinks ?? rep.VideoLinks, ct) is { } err) return ApiResults.Problem(err);
            rep.MatchObserved = match.Trim(); rep.ObservedAt = r.ObservedAt ?? rep.ObservedAt; rep.RatingsJson = JsonSerializer.Serialize(ratings); rep.OverallRating = overall;
            rep.PotentialRating = potential; rep.Recommendation = r.Recommendation ?? rep.Recommendation; if (r.Comment is not null) rep.Comment = r.Comment.Trim(); rep.VideoLinks = r.VideoLinks ?? rep.VideoLinks;
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return Concurrency(); }
            return Results.Ok(ToDto(rep));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Write));

        app.MapDelete("/api/v1/scout-reports/{id:guid}", async (Guid id, ClaimsPrincipal u, ScoutingDbContext db, CancellationToken ct) =>
        {
            var rep = await db.Reports.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (rep is null) return ApiResults.Problem(Error.NotFound("scouting.report_not_found", "Звіт не знайдено"));
            if (!ScoutingAccess.IsDirector(u) && rep.ScoutId != u.UserIdOf()) return Forbidden("scouting.not_owner", "Скаут видаляє лише власні звіти");
            db.Reports.Remove(rep); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.Write));

        app.MapGet("/api/v1/shortlists", async (ScoutingDbContext db, string? position, CancellationToken ct) =>
        {
            var q = db.Shortlists.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(position)) q = q.Where(s => s.Position == position);
            return Results.Ok((await q.OrderBy(s => s.Title).ToListAsync(ct)).Select(s => new ShortlistDto(s.Id, s.Title, s.Position, s.Season, s.OwnerId, s.Version, null)).ToList());
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistRead));

        app.MapGet("/api/v1/shortlists/{id:guid}", async (Guid id, ScoutingDbContext db, CancellationToken ct) =>
        {
            var s = await db.Shortlists.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (s is null) return ApiResults.Problem(Error.NotFound("scouting.shortlist_not_found", "Шорт-лист не знайдено"));
            var ids = s.Items.Select(i => i.CandidateId).ToList();
            var names = await db.Candidates.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.LastName + " " + c.FirstName, ct);
            return Results.Ok(new ShortlistDto(s.Id, s.Title, s.Position, s.Season, s.OwnerId, s.Version,
                s.Items.OrderBy(i => i.Rank).Select(i => new ShortlistItemDto(i.CandidateId, i.Rank, i.Note, names.GetValueOrDefault(i.CandidateId))).ToList()));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistRead));

        app.MapPost("/api/v1/shortlists", async (ShortlistRequest r, ClaimsPrincipal u, ScoutingDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Title) || string.IsNullOrWhiteSpace(r.Position) || string.IsNullOrWhiteSpace(r.Season))
                return ApiResults.Problem(Error.Validation("scouting.shortlist.fields_required", "Вкажіть назву, позицію й сезон"));
            var s = new Shortlist(r.Title.Trim(), r.Position.Trim(), r.Season.Trim(), u.UserIdOf() ?? Guid.Empty);
            db.Shortlists.Add(s); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/shortlists/{s.Id}", new ShortlistDto(s.Id, s.Title, s.Position, s.Season, s.OwnerId, s.Version, []));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistWrite));

        app.MapPatch("/api/v1/shortlists/{id:guid}", async (Guid id, ShortlistRequest r, ScoutingDbContext db, CancellationToken ct) =>
        {
            var s = await db.Shortlists.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (s is null) return ApiResults.Problem(Error.NotFound("scouting.shortlist_not_found", "Шорт-лист не знайдено"));
            if (!string.IsNullOrWhiteSpace(r.Title)) s.Title = r.Title.Trim();
            if (!string.IsNullOrWhiteSpace(r.Position)) s.Position = r.Position.Trim();
            if (!string.IsNullOrWhiteSpace(r.Season)) s.Season = r.Season.Trim();
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ShortlistDto(s.Id, s.Title, s.Position, s.Season, s.OwnerId, s.Version, null));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistWrite));

        app.MapDelete("/api/v1/shortlists/{id:guid}", async (Guid id, ScoutingDbContext db, CancellationToken ct) =>
        {
            var s = await db.Shortlists.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (s is null) return ApiResults.Problem(Error.NotFound("scouting.shortlist_not_found", "Шорт-лист не знайдено"));
            db.Shortlists.Remove(s); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistWrite));

        app.MapPut("/api/v1/shortlists/{id:guid}/items", async (Guid id, PutShortlistItemsRequest r, ScoutingDbContext db, CancellationToken ct) =>
        {
            var s = await db.Shortlists.Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (s is null) return ApiResults.Problem(Error.NotFound("scouting.shortlist_not_found", "Шорт-лист не знайдено"));
            var input = r.Items.GroupBy(i => i.CandidateId).Select(g => g.Last()).ToList();
            var ids = input.Select(i => i.CandidateId).ToList();
            if (await db.Candidates.CountAsync(c => ids.Contains(c.Id), ct) != ids.Count) return ApiResults.Problem(Error.Validation("scouting.shortlist.candidate_unknown", "Невідомий кандидат у списку"));
            s.Items.RemoveAll(i => !ids.Contains(i.CandidateId));
            foreach (var i in input)
            {
                var ex = s.Items.FirstOrDefault(x => x.CandidateId == i.CandidateId);
                if (ex is null) s.Items.Add(new ShortlistItem { ShortlistId = s.Id, CandidateId = i.CandidateId, Rank = i.Rank, Note = i.Note });
                else { ex.Rank = i.Rank; ex.Note = i.Note; }
            }
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistWrite));

        app.MapGet("/api/v1/shortlists/{id:guid}/compare", async (Guid id, string? candidateIds, ScoutingDbContext db, CancellationToken ct) =>
        {
            var ids = (candidateIds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => Guid.TryParse(x, out var g) ? g : Guid.Empty).Distinct().ToList();
            if (ids.Count is < 2 or > 4 || ids.Contains(Guid.Empty)) return ApiResults.Problem(Error.Validation("scouting.compare.count_invalid", "Потрібно від 2 до 4 кандидатів (candidateIds через кому)"));
            var s = await db.Shortlists.AsNoTracking().Include(x => x.Items).FirstOrDefaultAsync(x => x.Id == id, ct);
            if (s is null) return ApiResults.Problem(Error.NotFound("scouting.shortlist_not_found", "Шорт-лист не знайдено"));
            if (ids.Any(c => s.Items.All(i => i.CandidateId != c))) return ApiResults.Problem(Error.Unprocessable("scouting.compare.not_in_shortlist", "Усі кандидати мають входити до шорт-листа"));
            var names = await db.Candidates.AsNoTracking().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.LastName + " " + c.FirstName, ct);
            var reports = await db.Reports.AsNoTracking().Where(r => ids.Contains(r.CandidateId)).ToListAsync(ct);
            var rows = ids.Select(cid =>
            {
                var rs = reports.Where(r => r.CandidateId == cid).ToList();
                var agg = rs.SelectMany(r => r.Ratings).GroupBy(x => x.Key).ToDictionary(g => g.Key, g => Math.Round(g.Average(x => (double)x.Value), 2));
                return new CompareRowDto(cid, names.GetValueOrDefault(cid, ""), rs.Count, rs.Count == 0 ? null : Math.Round(rs.Average(r => (double)r.OverallRating), 2),
                    rs.Count == 0 ? null : Math.Round(rs.Average(r => (double)r.PotentialRating), 2), agg);
            }).ToList();
            var used = rows.SelectMany(r => r.Ratings.Keys).Distinct().ToList();
            var crit = (await db.Criteria.AsNoTracking().Where(c => used.Contains(c.Key)).OrderBy(c => c.Key).ToListAsync(ct)).Select(c => new CriterionDto(c.Key, c.NameUk, c.NameEn, c.PositionGroup)).ToList();
            return Results.Ok(new CompareDto(crit, rows));
        }).RequireAuthorization(a => a.RequireRole(ScoutingAccess.ShortlistRead));

        return app;
    }
}

/// <summary>Підключення ендпоїнтів модуля Scouting.</summary>
public static class ScoutingEndpointExtensions
{
    /// <summary>Підключає ендпоїнти скаутингу.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapScoutingModuleEndpoints(this IEndpointRouteBuilder app) => app.MapScoutingEndpoints();
}
