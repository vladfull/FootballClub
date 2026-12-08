using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Medical;

/// <summary>Медична картка у відповіді API.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="BloodType">Група крові.</param>
/// <param name="Allergies">Алергії.</param>
/// <param name="ChronicConditions">Хронічні стани.</param>
/// <param name="Version">Версія (0, якщо картку ще не створено).</param>
public sealed record MedicalCardDto(Guid PlayerId, string? BloodType, string? Allergies, string? ChronicConditions, uint Version);

/// <summary>Тіло запиту оновлення картки.</summary>
/// <param name="BloodType">Група крові.</param>
/// <param name="Allergies">Алергії.</param>
/// <param name="ChronicConditions">Хронічні стани.</param>
public sealed record PutCardRequest(string? BloodType, string? Allergies, string? ChronicConditions);

/// <summary>Тіло запиту відкриття медичного випадку.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="CaseType">Тип випадку.</param>
/// <param name="BodyArea">Ділянка тіла.</param>
/// <param name="Severity">Тяжкість.</param>
/// <param name="Diagnosis">Діагноз.</param>
/// <param name="Mechanism">Механізм травми.</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
public sealed record CreateCaseRequest(Guid PlayerId, CaseType CaseType, string? BodyArea, Severity Severity, string Diagnosis,
    string? Mechanism, DateOnly? ExpectedReturnDate);

/// <summary>Тіло запиту часткового оновлення випадку.</summary>
/// <param name="Version">Версія для оптимістичного блокування.</param>
/// <param name="BodyArea">Ділянка тіла.</param>
/// <param name="Severity">Тяжкість.</param>
/// <param name="Diagnosis">Діагноз.</param>
/// <param name="Mechanism">Механізм.</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
public sealed record PatchCaseRequest(uint? Version, string? BodyArea, Severity? Severity, string? Diagnosis, string? Mechanism, DateOnly? ExpectedReturnDate);

/// <summary>Медичний випадок у відповіді API (містить діагноз: лише для ролі Medical).</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="PlayerId">Гравець.</param>
/// <param name="PlayerName">Прізвище та ім'я гравця.</param>
/// <param name="OpenedAt">Відкрито.</param>
/// <param name="ClosedAt">Закрито.</param>
/// <param name="CaseType">Тип.</param>
/// <param name="BodyArea">Ділянка тіла.</param>
/// <param name="Severity">Тяжкість.</param>
/// <param name="Diagnosis">Діагноз.</param>
/// <param name="Mechanism">Механізм.</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
/// <param name="Status">Статус.</param>
/// <param name="Version">Версія.</param>
public sealed record CaseDto(Guid Id, Guid PlayerId, string? PlayerName, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, CaseType CaseType,
    string? BodyArea, Severity Severity, string Diagnosis, string? Mechanism, DateOnly? ExpectedReturnDate, CaseStatus Status, uint Version);

/// <summary>Тіло запиту додавання медичного запису.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="CaseId">Випадок.</param>
/// <param name="RecordType">Тип запису.</param>
/// <param name="ClinicalNotes">Клінічні нотатки.</param>
/// <param name="RecordedAt">Момент події (за замовчуванням — зараз).</param>
/// <param name="AttachmentKeys">Ключі вкладень.</param>
public sealed record CreateRecordRequest(Guid PlayerId, Guid? CaseId, RecordType RecordType, string ClinicalNotes, DateTimeOffset? RecordedAt, string[]? AttachmentKeys);

/// <summary>Тіло запиту анулювання запису.</summary>
/// <param name="Reason">Пояснення (обов'язкове).</param>
public sealed record VoidRecordRequest(string? Reason);

/// <summary>Медичний запис у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="PlayerId">Гравець.</param>
/// <param name="CaseId">Випадок.</param>
/// <param name="RecordType">Тип.</param>
/// <param name="RecordedAt">Момент події.</param>
/// <param name="AuthorId">Автор.</param>
/// <param name="ClinicalNotes">Нотатки.</param>
/// <param name="AttachmentKeys">Вкладення.</param>
/// <param name="VoidedAt">Анульовано.</param>
/// <param name="VoidedBy">Хто анулював.</param>
/// <param name="VoidReason">Пояснення анулювання.</param>
public sealed record RecordDto(Guid Id, Guid PlayerId, Guid? CaseId, RecordType RecordType, DateTimeOffset RecordedAt, Guid AuthorId,
    string ClinicalNotes, string[] AttachmentKeys, DateTimeOffset? VoidedAt, Guid? VoidedBy, string? VoidReason);

/// <summary>Тіло запиту планування огляду.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="CaseId">Випадок.</param>
/// <param name="DueAt">Коли.</param>
/// <param name="Kind">Вид огляду.</param>
public sealed record CreateCheckupRequest(Guid PlayerId, Guid? CaseId, DateTimeOffset DueAt, string Kind);

/// <summary>Запланований огляд у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="PlayerId">Гравець.</param>
/// <param name="PlayerName">Прізвище та ім'я.</param>
/// <param name="CaseId">Випадок.</param>
/// <param name="DueAt">Коли.</param>
/// <param name="Kind">Вид.</param>
/// <param name="DoneAt">Виконано.</param>
public sealed record CheckupDto(Guid Id, Guid PlayerId, string? PlayerName, Guid? CaseId, DateTimeOffset DueAt, string Kind, DateTimeOffset? DoneAt);

/// <summary>Працівник, якого можна вказати як погоджувача переходу (тренер із фізпідготовки).</summary>
/// <param name="UserId">Обліковий запис.</param>
/// <param name="FullName">Прізвище та ім'я.</param>
/// <param name="Position">Посада.</param>
public sealed record ApproverDto(Guid UserId, string FullName, string Position);

/// <summary>Ендпоїнти медичних даних: картки, випадки, записи, огляди. Кожне читання медичного вмісту пишеться в <c>audit.access_log</c>.</summary>
public static class MedicalEndpoints
{
    internal static IResult PlayerNotFound() => ApiResults.Problem(Error.NotFound("medical.player_not_found", "Гравця не знайдено"));
    internal static IResult OutOfScope() => ApiResults.Problem(Error.Forbidden("medical.player_out_of_scope", "Гравець не належить до ваших команд"));
    internal static IResult Concurrency() => ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть"));

    /// <summary>Команди, якими обмежено користувача, або <c>null</c>, якщо обмеження немає (Admin, SportingDirector).</summary>
    internal static IReadOnlyCollection<Guid>? ScopeOf(ClaimsPrincipal u)
    {
        var roles = u.RolesOf();
        return roles.Contains(Roles.Admin) || roles.Contains(Roles.SportingDirector) || roles.Contains(Roles.Executive) ? null : u.TeamsOf();
    }

    /// <summary>Перевіряє існування гравця й доступ до нього за командою; повертає відповідь-помилку або <c>null</c>.</summary>
    internal static async Task<(PlayerBrief? Player, IResult? Error)> Guard(Guid playerId, ClaimsPrincipal user, IPlayerDirectory dir, CancellationToken ct)
    {
        var p = await dir.GetAsync(playerId, ct);
        if (p is null) return (null, PlayerNotFound());
        var scope = ScopeOf(user);
        return scope is not null && !scope.Contains(p.TeamId) ? (null, OutOfScope()) : (p, null);
    }

    private static CaseDto ToDto(MedicalCase c, string? name) => new(c.Id, c.PlayerId, name, c.OpenedAt, c.ClosedAt, c.CaseType, c.BodyArea,
        c.Severity, c.Diagnosis, c.Mechanism, c.ExpectedReturnDate, c.Status, c.Version);

    private static RecordDto ToDto(MedicalRecord r) => new(r.Id, r.PlayerId, r.CaseId, r.RecordType, r.RecordedAt, r.AuthorId, r.ClinicalNotes,
        r.AttachmentKeys, r.VoidedAt, r.VoidedBy, r.VoidReason);

    private static CheckupDto ToDto(ScheduledCheckup c, string? name) => new(c.Id, c.PlayerId, name, c.CaseId, c.DueAt, c.Kind, c.DoneAt);

    private static async Task<IReadOnlyList<Guid>?> ScopedPlayers(ClaimsPrincipal user, IPlayerDirectory dir, CancellationToken ct)
    {
        var scope = ScopeOf(user);
        if (scope is null) return null;
        var ids = new List<Guid>();
        foreach (var t in scope) ids.AddRange((await dir.ListByTeamAsync(t, ct)).Select(p => p.Id));
        return ids;
    }

    private static async Task<Dictionary<Guid, string>> Names(IEnumerable<Guid> ids, IPlayerDirectory dir, CancellationToken ct) =>
        (await dir.GetManyAsync(ids.Distinct().ToList(), ct)).ToDictionary(p => p.Id, p => p.FullName);

    /// <summary>Підключає ендпоїнти <c>/api/v1/medical</c> (політики <c>MedicalRead</c>/<c>MedicalWrite</c> вимагають роль Medical і MFA).</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapMedicalEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/medical");

        g.MapGet("players/{id:guid}/card", async (Guid id, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, ICurrentUser me, CancellationToken ct) =>
        {
            if ((await Guard(id, user, dir, ct)).Error is { } err) return err;
            var c = await db.Cards.AsNoTracking().FirstOrDefaultAsync(x => x.PlayerId == id, ct);
            db.LogAccess(me, "MedicalCard", id.ToString());
            await db.SaveChangesAsync(ct);
            return Results.Ok(c is null ? new MedicalCardDto(id, null, null, null, 0) : new MedicalCardDto(id, c.BloodType, c.Allergies, c.ChronicConditions, c.Version));
        }).RequireAuthorization(Policies.MedicalRead);

        g.MapPut("players/{id:guid}/card", async (Guid id, PutCardRequest r, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            if ((await Guard(id, user, dir, ct)).Error is { } err) return err;
            var c = await db.Cards.FirstOrDefaultAsync(x => x.PlayerId == id, ct);
            if (c is null) db.Cards.Add(c = new MedicalCard { PlayerId = id });
            else c.UpdatedAt = DateTimeOffset.UtcNow;
            c.BloodType = r.BloodType; c.Allergies = r.Allergies; c.ChronicConditions = r.ChronicConditions;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Concurrency(); }
            await db.Entry(c).ReloadAsync(ct);
            return Results.Ok(new MedicalCardDto(id, c.BloodType, c.Allergies, c.ChronicConditions, c.Version));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapGet("cases", async (ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, ICurrentUser me, Guid? playerId, CaseStatus? status, int? page, int? pageSize, CancellationToken ct) =>
        {
            var q = db.Cases.AsNoTracking().AsQueryable();
            if (await ScopedPlayers(user, dir, ct) is { } scope) q = q.Where(c => scope.Contains(c.PlayerId));
            if (playerId is not null) q = q.Where(c => c.PlayerId == playerId);
            if (status is not null) q = q.Where(c => c.Status == status);
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(c => c.OpenedAt).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            var names = await Names(rows.Select(c => c.PlayerId), dir, ct);
            foreach (var c in rows) db.LogAccess(me, "MedicalCase", c.Id.ToString(), "List");
            await db.SaveChangesAsync(ct);
            return Results.Ok(new PagedResult<CaseDto>(rows.Select(c => ToDto(c, names.GetValueOrDefault(c.PlayerId))).ToList(), p, ps, total));
        }).RequireAuthorization(Policies.MedicalRead);

        g.MapGet("cases/{id:guid}", async (Guid id, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, ICurrentUser me, CancellationToken ct) =>
        {
            var c = await db.Cases.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("medical.case_not_found", "Випадок не знайдено"));
            var (pl, err) = await Guard(c.PlayerId, user, dir, ct);
            if (err is not null) return err;
            db.LogAccess(me, "MedicalCase", id.ToString());
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(c, pl!.FullName));
        }).RequireAuthorization(Policies.MedicalRead);

        g.MapPost("cases", async (CreateCaseRequest r, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            var (pl, err) = await Guard(r.PlayerId, user, dir, ct);
            if (err is not null) return err;
            if (string.IsNullOrWhiteSpace(r.Diagnosis))
                return ApiResults.Problem(Error.Validation("medical.diagnosis_required", "Діагноз обов'язковий"));
            var c = new MedicalCase
            {
                PlayerId = r.PlayerId, CaseType = r.CaseType, BodyArea = r.BodyArea?.Trim(), Severity = r.Severity, Diagnosis = r.Diagnosis.Trim(),
                Mechanism = r.Mechanism?.Trim(), ExpectedReturnDate = r.ExpectedReturnDate,
            };
            db.Cases.Add(c);
            await db.SaveChangesAsync(ct);
            await db.Entry(c).ReloadAsync(ct);
            return Results.Created($"/api/v1/medical/cases/{c.Id}", ToDto(c, pl!.FullName));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapPatch("cases/{id:guid}", async (Guid id, PatchCaseRequest r, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            if (r.Version is null) return ApiResults.Problem(Error.Validation("common.version_required", "Потрібне поле version"));
            var c = await db.Cases.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("medical.case_not_found", "Випадок не знайдено"));
            var (pl, err) = await Guard(c.PlayerId, user, dir, ct);
            if (err is not null) return err;
            if (c.Status == CaseStatus.Closed) return ApiResults.Problem(Error.Unprocessable("medical.case_closed", "Закритий випадок не редагується"));
            db.Entry(c).Property(x => x.Version).OriginalValue = r.Version.Value;
            if (r.BodyArea is not null) c.BodyArea = r.BodyArea.Trim();
            if (r.Severity is not null) c.Severity = r.Severity.Value;
            if (r.Diagnosis is not null)
            {
                if (string.IsNullOrWhiteSpace(r.Diagnosis)) return ApiResults.Problem(Error.Validation("medical.diagnosis_required", "Діагноз обов'язковий"));
                c.Diagnosis = r.Diagnosis.Trim();
            }
            if (r.Mechanism is not null) c.Mechanism = r.Mechanism.Trim();
            if (r.ExpectedReturnDate is not null) c.ExpectedReturnDate = r.ExpectedReturnDate;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Concurrency(); }
            await db.Entry(c).ReloadAsync(ct);
            return Results.Ok(ToDto(c, pl!.FullName));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapPost("cases/{id:guid}/close", async (Guid id, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            var c = await db.Cases.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("medical.case_not_found", "Випадок не знайдено"));
            var (pl, err) = await Guard(c.PlayerId, user, dir, ct);
            if (err is not null) return err;
            if (c.Status == CaseStatus.Closed) return ApiResults.Problem(Error.Conflict("medical.case_already_closed", "Випадок уже закрито"));
            var cl = await db.Clearances.AsNoTracking().FirstOrDefaultAsync(x => x.PlayerId == c.PlayerId, ct);
            if (cl is { Status: not Contracts.ClearanceState.Cleared, CaseId: { } linked } && linked == c.Id)
                return ApiResults.Problem(Error.Unprocessable("medical.case_blocks_clearance", "Випадок обмежує допуск гравця: спершу поверніть статус Cleared"));
            c.Status = CaseStatus.Closed; c.ClosedAt = DateTimeOffset.UtcNow;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return Concurrency(); }
            await db.Entry(c).ReloadAsync(ct);
            return Results.Ok(ToDto(c, pl!.FullName));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapGet("players/{id:guid}/records", async (Guid id, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, ICurrentUser me, Guid? caseId, CancellationToken ct) =>
        {
            if ((await Guard(id, user, dir, ct)).Error is { } err) return err;
            var q = db.Records.AsNoTracking().Where(r => r.PlayerId == id);
            if (caseId is not null) q = q.Where(r => r.CaseId == caseId);
            var rows = await q.OrderByDescending(r => r.RecordedAt).Take(500).ToListAsync(ct);
            foreach (var r in rows) db.LogAccess(me, "MedicalRecord", r.Id.ToString());
            if (rows.Count == 0) db.LogAccess(me, "MedicalRecord", $"player:{id}", "List");
            await db.SaveChangesAsync(ct);
            return Results.Ok(rows.Select(ToDto).ToList());
        }).RequireAuthorization(Policies.MedicalRead);

        g.MapPost("records", async (CreateRecordRequest r, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            if ((await Guard(r.PlayerId, user, dir, ct)).Error is { } err) return err;
            if (string.IsNullOrWhiteSpace(r.ClinicalNotes))
                return ApiResults.Problem(Error.Validation("medical.notes_required", "Клінічні нотатки обов'язкові"));
            if (r.CaseId is { } cid && !await db.Cases.AnyAsync(c => c.Id == cid && c.PlayerId == r.PlayerId, ct))
                return ApiResults.Problem(Error.Validation("medical.case_mismatch", "Випадок не належить цьому гравцеві"));
            var rec = new MedicalRecord
            {
                PlayerId = r.PlayerId, CaseId = r.CaseId, RecordType = r.RecordType, ClinicalNotes = r.ClinicalNotes.Trim(),
                RecordedAt = r.RecordedAt ?? DateTimeOffset.UtcNow, AttachmentKeys = r.AttachmentKeys ?? [],
                AuthorId = user.UserIdOf() ?? Guid.Empty,
            };
            db.Records.Add(rec);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/medical/records/{rec.Id}", ToDto(rec));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapPost("records/{id:guid}/void", async (Guid id, VoidRecordRequest r, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Reason))
                return ApiResults.Problem(Error.Validation("medical.void_reason_required", "Для анулювання потрібне пояснення"));
            var rec = await db.Records.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (rec is null) return ApiResults.Problem(Error.NotFound("medical.record_not_found", "Запис не знайдено"));
            if ((await Guard(rec.PlayerId, user, dir, ct)).Error is { } err) return err;
            if (rec.VoidedAt is not null) return ApiResults.Problem(Error.Conflict("medical.record_already_voided", "Запис уже анульовано"));
            rec.VoidedAt = DateTimeOffset.UtcNow; rec.VoidedBy = user.UserIdOf(); rec.VoidReason = r.Reason.Trim();
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(rec));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapGet("checkups", async (ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, ICurrentUser me, DateOnly? date, Guid? playerId, bool? open, CancellationToken ct) =>
        {
            var q = db.Checkups.AsNoTracking().AsQueryable();
            if (await ScopedPlayers(user, dir, ct) is { } scope) q = q.Where(c => scope.Contains(c.PlayerId));
            if (playerId is not null) q = q.Where(c => c.PlayerId == playerId);
            if (open == true) q = q.Where(c => c.DoneAt == null);
            if (date is not null)
            {
                var from = new DateTimeOffset(date.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
                q = q.Where(c => c.DueAt >= from && c.DueAt < from.AddDays(1));
            }
            var rows = await q.OrderBy(c => c.DueAt).Take(500).ToListAsync(ct);
            var names = await Names(rows.Select(c => c.PlayerId), dir, ct);
            db.LogAccess(me, "ScheduledCheckup", null, "List");
            await db.SaveChangesAsync(ct);
            return Results.Ok(rows.Select(c => ToDto(c, names.GetValueOrDefault(c.PlayerId))).ToList());
        }).RequireAuthorization(Policies.MedicalRead);

        g.MapPost("checkups", async (CreateCheckupRequest r, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            var (pl, err) = await Guard(r.PlayerId, user, dir, ct);
            if (err is not null) return err;
            if (string.IsNullOrWhiteSpace(r.Kind)) return ApiResults.Problem(Error.Validation("medical.kind_required", "Вкажіть вид огляду"));
            if (r.CaseId is { } cid && !await db.Cases.AnyAsync(c => c.Id == cid && c.PlayerId == r.PlayerId, ct))
                return ApiResults.Problem(Error.Validation("medical.case_mismatch", "Випадок не належить цьому гравцеві"));
            var c = new ScheduledCheckup { PlayerId = r.PlayerId, CaseId = r.CaseId, DueAt = r.DueAt, Kind = r.Kind.Trim() };
            db.Checkups.Add(c);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/medical/checkups/{c.Id}", ToDto(c, pl!.FullName));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapPost("checkups/{id:guid}/done", async (Guid id, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            var c = await db.Checkups.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (c is null) return ApiResults.Problem(Error.NotFound("medical.checkup_not_found", "Огляд не знайдено"));
            var (pl, err) = await Guard(c.PlayerId, user, dir, ct);
            if (err is not null) return err;
            c.DoneAt ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.Ok(ToDto(c, pl!.FullName));
        }).RequireAuthorization(Policies.MedicalWrite);

        g.MapGet("approvers", async (IPlayerDirectory dir, CancellationToken ct) =>
            Results.Ok((await dir.StaffAsync("Coaching", ct)).Where(s => s.UserId is not null)
                .Select(s => new ApproverDto(s.UserId!.Value, s.FullName, s.Position)).ToList()))
            .RequireAuthorization(Policies.MedicalRead);

        return app;
    }
}
