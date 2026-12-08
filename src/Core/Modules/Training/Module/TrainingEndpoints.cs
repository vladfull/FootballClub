using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Medical.Contracts;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Training;

/// <summary>Вправа у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Order">Порядок.</param>
/// <param name="Name">Назва.</param>
/// <param name="DurationMin">Тривалість, хв.</param>
/// <param name="Intensity">Інтенсивність 1–10.</param>
/// <param name="PlannedLoad">Планове навантаження.</param>
public sealed record ExerciseDto(Guid Id, int Order, string Name, int DurationMin, int Intensity, int PlannedLoad);

/// <summary>Учасник тренування у відповіді API.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="PlayerName">Прізвище та ім'я.</param>
/// <param name="Participation">Характер участі.</param>
public sealed record ParticipantDto(Guid PlayerId, string? PlayerName, Participation Participation);

/// <summary>Попередження про допуск гравця-учасника; діагнозу не містить.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="PlayerName">Прізвище та ім'я.</param>
/// <param name="Status">Статус допуску.</param>
/// <param name="Restrictions">Обмеження (для <c>LimitedClearance</c>).</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
public sealed record ClearanceWarningDto(Guid PlayerId, string? PlayerName, ClearanceState Status, string? Restrictions, DateOnly? ExpectedReturnDate);

/// <summary>Тренування у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="MicrocycleId">Мікроцикл.</param>
/// <param name="StartsAt">Початок.</param>
/// <param name="DurationMin">Тривалість, хв.</param>
/// <param name="Type">Тип.</param>
/// <param name="PlannedLoad">Планове навантаження.</param>
/// <param name="Status">Статус.</param>
/// <param name="CancelReason">Причина скасування.</param>
/// <param name="Version">Версія.</param>
/// <param name="Exercises">Вправи (у деталях).</param>
/// <param name="Participants">Учасники (у деталях).</param>
/// <param name="Warnings">Попередження про допуск учасників (у деталях).</param>
public sealed record SessionDto(Guid Id, Guid TeamId, Guid? MicrocycleId, DateTimeOffset StartsAt, int DurationMin, string Type, int PlannedLoad,
    SessionStatus Status, string? CancelReason, uint Version, IReadOnlyList<ExerciseDto>? Exercises, IReadOnlyList<ParticipantDto>? Participants,
    IReadOnlyList<ClearanceWarningDto>? Warnings);

/// <summary>Мікроцикл у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="StartDate">Перший день.</param>
/// <param name="EndDate">Останній день.</param>
/// <param name="Goal">Мета.</param>
/// <param name="TemplateOf">Мікроцикл, з якого скопійовано.</param>
/// <param name="Version">Версія.</param>
/// <param name="Sessions">Тренування (у деталях).</param>
public sealed record MicrocycleDto(Guid Id, Guid TeamId, DateOnly StartDate, DateOnly EndDate, string? Goal, Guid? TemplateOf, uint Version, IReadOnlyList<SessionDto>? Sessions);

/// <summary>Вправа у запиті.</summary>
/// <param name="Name">Назва.</param>
/// <param name="DurationMin">Тривалість, хв.</param>
/// <param name="Intensity">Інтенсивність 1–10.</param>
/// <param name="PlannedLoad">Планове навантаження (за замовчуванням тривалість × інтенсивність).</param>
public sealed record ExerciseInput(string Name, int DurationMin, int Intensity, int? PlannedLoad);

/// <summary>Учасник у запиті.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="Participation">Характер участі.</param>
public sealed record ParticipantInput(Guid PlayerId, Participation Participation);

/// <summary>Тіло створення тренування.</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="MicrocycleId">Мікроцикл.</param>
/// <param name="StartsAt">Початок.</param>
/// <param name="DurationMin">Тривалість, хв.</param>
/// <param name="Type">Тип.</param>
/// <param name="PlannedLoad">Планове навантаження (якщо немає вправ).</param>
/// <param name="Exercises">Вправи.</param>
/// <param name="Participants">Учасники.</param>
public sealed record CreateSessionRequest(Guid TeamId, Guid? MicrocycleId, DateTimeOffset StartsAt, int DurationMin, string Type, int? PlannedLoad,
    IReadOnlyList<ExerciseInput>? Exercises, IReadOnlyList<ParticipantInput>? Participants);

/// <summary>Тіло зміни тренування.</summary>
/// <param name="Version">Версія для оптимістичного блокування.</param>
/// <param name="StartsAt">Початок.</param>
/// <param name="DurationMin">Тривалість, хв.</param>
/// <param name="Type">Тип.</param>
/// <param name="PlannedLoad">Планове навантаження (враховується, лише якщо немає вправ).</param>
/// <param name="MicrocycleId">Мікроцикл.</param>
public sealed record PatchSessionRequest(uint? Version, DateTimeOffset? StartsAt, int? DurationMin, string? Type, int? PlannedLoad, Guid? MicrocycleId);

/// <summary>Тіло скасування тренування.</summary>
/// <param name="Reason">Причина.</param>
public sealed record CancelSessionRequest(string Reason);

/// <summary>Тіло копіювання тренування.</summary>
/// <param name="StartsAt">Новий початок.</param>
public sealed record CopySessionRequest(DateTimeOffset StartsAt);

/// <summary>Тіло створення мікроциклу.</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="StartDate">Перший день.</param>
/// <param name="EndDate">Останній день.</param>
/// <param name="Goal">Мета.</param>
public sealed record CreateMicrocycleRequest(Guid TeamId, DateOnly StartDate, DateOnly EndDate, string? Goal);

/// <summary>Тіло зміни мікроциклу.</summary>
/// <param name="Version">Версія.</param>
/// <param name="StartDate">Перший день.</param>
/// <param name="EndDate">Останній день.</param>
/// <param name="Goal">Мета.</param>
public sealed record PatchMicrocycleRequest(uint? Version, DateOnly? StartDate, DateOnly? EndDate, string? Goal);

/// <summary>Тіло копіювання мікроциклу (тижня).</summary>
/// <param name="StartDate">Перший день нового мікроциклу.</param>
public sealed record CopyMicrocycleRequest(DateOnly StartDate);

/// <summary>Тіло копіювання тижня тренувань.</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="From">Перший день вихідного тижня (7 днів).</param>
/// <param name="To">Перший день цільового тижня.</param>
public sealed record CopyWeekRequest(Guid TeamId, DateOnly From, DateOnly To);

/// <summary>Результат копіювання тижня.</summary>
/// <param name="MicrocycleId">Мікроцикл цільового тижня.</param>
/// <param name="Copied">Скільки тренувань скопійовано.</param>
public sealed record CopyWeekResult(Guid MicrocycleId, int Copied);

/// <summary>Тіло заміни складу учасників.</summary>
/// <param name="Participants">Учасники.</param>
public sealed record PutParticipantsRequest(IReadOnlyList<ParticipantInput> Participants);

/// <summary>Агрегат тренувань для керівництва (без персональних даних).</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="From">Початок періоду.</param>
/// <param name="To">Кінець періоду.</param>
/// <param name="Planned">Заплановано.</param>
/// <param name="Done">Проведено.</param>
/// <param name="Cancelled">Скасовано.</param>
/// <param name="TotalMinutes">Сумарна тривалість проведених, хв.</param>
public sealed record TrainingSummaryDto(Guid TeamId, DateOnly From, DateOnly To, int Planned, int Done, int Cancelled, int TotalMinutes);

/// <summary>Ендпоїнти планування тренувань.</summary>
public static class TrainingEndpoints
{
    private static IResult OutOfScope() => ApiResults.Problem(Error.Forbidden("training.team_out_of_scope", "Команда не належить до ваших команд"));
    private static IResult Concurrency() => ApiResults.Problem(Error.Conflict("common.concurrency_conflict", "Запис змінено іншим користувачем; оновіть дані й повторіть"));
    private static IResult NotFoundSession() => ApiResults.Problem(Error.NotFound("training.session.not_found", "Тренування не знайдено"));
    private static IResult NotFoundMicrocycle() => ApiResults.Problem(Error.NotFound("training.microcycle.not_found", "Мікроцикл не знайдено"));
    private static IResult NotEditable() => ApiResults.Problem(Error.Unprocessable("training.session.not_editable", "Змінювати можна лише заплановане тренування, що ще не почалося"));

    private static Error? ValidateSession(int duration, string? type) =>
        duration is < 1 or > 300 ? Error.Validation("training.session.duration_invalid", "Тривалість має бути від 1 до 300 хв")
        : string.IsNullOrWhiteSpace(type) || type.Trim().Length > 40 ? Error.Validation("training.session.type_invalid", "Вкажіть тип тренування (до 40 символів)")
        : null;

    private static Error? ValidateExercise(ExerciseInput x) =>
        string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 200 ? Error.Validation("training.exercise.name_invalid", "Вкажіть назву вправи (до 200 символів)")
        : x.DurationMin is < 1 or > 300 ? Error.Validation("training.exercise.duration_invalid", "Тривалість вправи має бути від 1 до 300 хв")
        : x.Intensity is < 1 or > 10 ? Error.Validation("training.exercise.intensity_invalid", "Інтенсивність має бути від 1 до 10")
        : null;

    private static Exercise ToExercise(ExerciseInput x, int order) => new()
    {
        Order = order, Name = x.Name.Trim(), DurationMin = x.DurationMin, Intensity = x.Intensity, PlannedLoad = x.PlannedLoad ?? x.DurationMin * x.Intensity
    };

    private static ExerciseDto ToDto(Exercise e) => new(e.Id, e.Order, e.Name, e.DurationMin, e.Intensity, e.PlannedLoad);

    private static SessionDto ToListDto(TrainingSession s) => new(s.Id, s.TeamId, s.MicrocycleId, s.StartsAt, s.DurationMin, s.Type, s.PlannedLoad,
        s.Status, s.CancelReason, s.Version, null, null, null);

    /// <summary>Будує повну відповідь по тренуванню з іменами гравців і попередженнями про допуск (без діагнозу).</summary>
    private static async Task<SessionDto> ToDetailAsync(TrainingSession s, IPlayerDirectory dir, IClearanceLookup clearance, CancellationToken ct)
    {
        var ids = s.Participants.Select(p => p.PlayerId).ToList();
        var names = ids.Count == 0 ? [] : (await dir.GetManyAsync(ids, ct)).ToDictionary(p => p.Id, p => p.FullName);
        var info = ids.Count == 0 ? new Dictionary<Guid, ClearanceInfo>() : (await clearance.GetInfoAsync(ids, ct)).ToDictionary(x => x.Key, x => x.Value);
        var warnings = s.Participants
            .Where(p => p.Participation != Participation.Absent && info.TryGetValue(p.PlayerId, out var i) && i.Status != ClearanceState.Cleared)
            .Select(p => { var i = info[p.PlayerId]; return new ClearanceWarningDto(p.PlayerId, names.GetValueOrDefault(p.PlayerId), i.Status, i.Restrictions, i.ExpectedReturnDate); })
            .OrderBy(w => w.PlayerName).ToList();
        return new SessionDto(s.Id, s.TeamId, s.MicrocycleId, s.StartsAt, s.DurationMin, s.Type, s.PlannedLoad, s.Status, s.CancelReason, s.Version,
            s.Exercises.OrderBy(e => e.Order).Select(ToDto).ToList(),
            s.Participants.Select(p => new ParticipantDto(p.PlayerId, names.GetValueOrDefault(p.PlayerId), p.Participation)).OrderBy(p => p.PlayerName).ToList(), warnings);
    }

    private static async Task<(TrainingSession? S, IResult? Err)> LoadSession(Guid id, ClaimsPrincipal u, TrainingDbContext db, bool track, CancellationToken ct)
    {
        IQueryable<TrainingSession> q = db.Sessions.Include(s => s.Exercises).Include(s => s.Participants);
        if (!track) q = q.AsNoTracking();
        var s = await q.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (s is null) return (null, NotFoundSession());
        return TrainingAccess.CanAccess(u, s.TeamId) ? (s, null) : (null, OutOfScope());
    }

    private static async Task<IResult?> SaveAsync(TrainingDbContext db, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); return null; }
        catch (DbUpdateConcurrencyException) { return Concurrency(); }
    }

    private static void Read(RouteHandlerBuilder b) => b.RequireAuthorization(p => p.RequireRole(TrainingAccess.Read));
    private static void Write(RouteHandlerBuilder b) => b.RequireAuthorization(p => p.RequireRole(TrainingAccess.Write));

    /// <summary>Підключає ендпоїнти мікроциклів, тренувань, вправ і учасників.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapTrainingEndpoints(this IEndpointRouteBuilder app)
    {
        Read(app.MapGet("/api/v1/microcycles", async (ClaimsPrincipal u, TrainingDbContext db, Guid teamId, DateOnly? from, DateOnly? to, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, teamId)) return OutOfScope();
            var q = db.Microcycles.AsNoTracking().Where(m => m.TeamId == teamId);
            if (from is { } f) q = q.Where(m => m.EndDate >= f);
            if (to is { } t) q = q.Where(m => m.StartDate <= t);
            var list = await q.OrderBy(m => m.StartDate).ToListAsync(ct);
            return Results.Ok(list.Select(m => new MicrocycleDto(m.Id, m.TeamId, m.StartDate, m.EndDate, m.Goal, m.TemplateOf, m.Version, null)).ToList());
        }));

        Read(app.MapGet("/api/v1/microcycles/{id:guid}", async (Guid id, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var m = await db.Microcycles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return NotFoundMicrocycle();
            if (!TrainingAccess.CanAccess(u, m.TeamId)) return OutOfScope();
            var sessions = await db.Sessions.AsNoTracking().Where(s => s.MicrocycleId == id).OrderBy(s => s.StartsAt).ToListAsync(ct);
            return Results.Ok(new MicrocycleDto(m.Id, m.TeamId, m.StartDate, m.EndDate, m.Goal, m.TemplateOf, m.Version, sessions.Select(ToListDto).ToList()));
        }));

        Write(app.MapPost("/api/v1/microcycles", async (CreateMicrocycleRequest r, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, r.TeamId)) return OutOfScope();
            if (r.EndDate < r.StartDate || r.EndDate.DayNumber - r.StartDate.DayNumber > 41)
                return ApiResults.Problem(Error.Validation("training.microcycle.period_invalid", "Кінець не може бути раніше початку; максимум 42 дні"));
            var m = new Microcycle(r.TeamId, r.StartDate, r.EndDate, r.Goal?.Trim());
            db.Microcycles.Add(m); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/microcycles/{m.Id}", new MicrocycleDto(m.Id, m.TeamId, m.StartDate, m.EndDate, m.Goal, m.TemplateOf, m.Version, null));
        }));

        Write(app.MapPatch("/api/v1/microcycles/{id:guid}", async (Guid id, PatchMicrocycleRequest r, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var m = await db.Microcycles.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return NotFoundMicrocycle();
            if (!TrainingAccess.CanAccess(u, m.TeamId)) return OutOfScope();
            if (r.Version is { } v) db.Entry(m).Property(p => p.Version).OriginalValue = v;
            m.StartDate = r.StartDate ?? m.StartDate; m.EndDate = r.EndDate ?? m.EndDate; if (r.Goal is not null) m.Goal = r.Goal.Trim();
            if (m.EndDate < m.StartDate) return ApiResults.Problem(Error.Validation("training.microcycle.period_invalid", "Кінець не може бути раніше початку"));
            if (await SaveAsync(db, ct) is { } err) return err;
            return Results.Ok(new MicrocycleDto(m.Id, m.TeamId, m.StartDate, m.EndDate, m.Goal, m.TemplateOf, m.Version, null));
        }));

        Write(app.MapDelete("/api/v1/microcycles/{id:guid}", async (Guid id, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var m = await db.Microcycles.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return NotFoundMicrocycle();
            if (!TrainingAccess.CanAccess(u, m.TeamId)) return OutOfScope();
            var now = DateTimeOffset.UtcNow;
            var sessions = await db.Sessions.Where(s => s.MicrocycleId == id).ToListAsync(ct);
            if (sessions.Any(s => s.Status == SessionStatus.Done || (s.Started(now) && s.Status != SessionStatus.Cancelled)))
                return ApiResults.Problem(Error.Conflict("training.microcycle.has_played_sessions", "У мікроциклі є проведені тренування — видалення неможливе (FR-05)"));
            db.Sessions.RemoveRange(sessions); db.Microcycles.Remove(m);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }));

        Write(app.MapPost("/api/v1/microcycles/{id:guid}/copy", async (Guid id, CopyMicrocycleRequest r, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var m = await db.Microcycles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            if (m is null) return NotFoundMicrocycle();
            if (!TrainingAccess.CanAccess(u, m.TeamId)) return OutOfScope();
            var shiftDays = r.StartDate.DayNumber - m.StartDate.DayNumber;
            var copy = new Microcycle(m.TeamId, r.StartDate, m.EndDate.AddDays(shiftDays), m.Goal, m.TemplateOf ?? m.Id);
            var src = await db.Sessions.AsNoTracking().Include(s => s.Exercises).Include(s => s.Participants)
                .Where(s => s.MicrocycleId == id && s.Status != SessionStatus.Cancelled).OrderBy(s => s.StartsAt).ToListAsync(ct);
            db.Microcycles.Add(copy);
            foreach (var s in src) db.Sessions.Add(CloneSession(s, copy.Id, s.StartsAt.AddDays(shiftDays)));
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/microcycles/{copy.Id}", new MicrocycleDto(copy.Id, copy.TeamId, copy.StartDate, copy.EndDate, copy.Goal, copy.TemplateOf, copy.Version, null));
        }));

        Read(app.MapGet("/api/v1/sessions", async (ClaimsPrincipal u, TrainingDbContext db, Guid teamId, DateTimeOffset? from, DateTimeOffset? to, SessionStatus? status, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, teamId)) return OutOfScope();
            var q = db.Sessions.AsNoTracking().Where(s => s.TeamId == teamId);
            if (from is { } f) q = q.Where(s => s.StartsAt >= f);
            if (to is { } t) q = q.Where(s => s.StartsAt < t);
            if (status is { } st) q = q.Where(s => s.Status == st);
            return Results.Ok((await q.OrderBy(s => s.StartsAt).ToListAsync(ct)).Select(ToListDto).ToList());
        }));

        Read(app.MapGet("/api/v1/sessions/{id:guid}", async (Guid id, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, false, ct);
            return err ?? Results.Ok(await ToDetailAsync(s!, dir, cl, ct));
        }));

        Write(app.MapPost("/api/v1/sessions", async (CreateSessionRequest r, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, r.TeamId)) return OutOfScope();
            if (ValidateSession(r.DurationMin, r.Type) is { } ve) return ApiResults.Problem(ve);
            if (r.MicrocycleId is { } mid && !await db.Microcycles.AnyAsync(m => m.Id == mid && m.TeamId == r.TeamId, ct))
                return ApiResults.Problem(Error.Validation("training.microcycle.mismatch", "Мікроцикл цієї команди не знайдено"));
            var s = new TrainingSession(r.TeamId, r.MicrocycleId, r.StartsAt, r.DurationMin, r.Type.Trim(), r.PlannedLoad ?? 0);
            var order = 1;
            foreach (var x in r.Exercises ?? [])
            {
                if (ValidateExercise(x) is { } xe) return ApiResults.Problem(xe);
                s.Exercises.Add(ToExercise(x, order++));
            }
            s.RecalculateLoad();
            if (r.Participants is { } ps && await ApplyParticipants(s, ps, dir, ct) is { } perr) return perr;
            db.Sessions.Add(s); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/sessions/{s.Id}", await ToDetailAsync(s, dir, cl, ct));
        }));

        Write(app.MapPatch("/api/v1/sessions/{id:guid}", async (Guid id, PatchSessionRequest r, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            if (s!.Status != SessionStatus.Planned || s.Started(DateTimeOffset.UtcNow)) return NotEditable();
            if (r.Version is { } v) db.Entry(s).Property(p => p.Version).OriginalValue = v;
            var dur = r.DurationMin ?? s.DurationMin; var type = r.Type ?? s.Type;
            if (ValidateSession(dur, type) is { } ve) return ApiResults.Problem(ve);
            if (r.MicrocycleId is { } mid && !await db.Microcycles.AnyAsync(m => m.Id == mid && m.TeamId == s.TeamId, ct))
                return ApiResults.Problem(Error.Validation("training.microcycle.mismatch", "Мікроцикл цієї команди не знайдено"));
            s.StartsAt = r.StartsAt ?? s.StartsAt; s.DurationMin = dur; s.Type = type.Trim(); s.MicrocycleId = r.MicrocycleId ?? s.MicrocycleId;
            if (r.PlannedLoad is { } pl && s.Exercises.Count == 0) s.PlannedLoad = pl;
            if (await SaveAsync(db, ct) is { } e) return e;
            return Results.Ok(await ToDetailAsync(s, dir, cl, ct));
        }));

        Write(app.MapDelete("/api/v1/sessions/{id:guid}", async (Guid id, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            if (s!.Status == SessionStatus.Done || (s.Status == SessionStatus.Planned && s.Started(DateTimeOffset.UtcNow))
                || await db.LoadMetrics.AnyAsync(m => m.SessionId == id, ct))
                return ApiResults.Problem(Error.Conflict("training.session.not_deletable", "Проведене тренування не видаляється; скасувати можна лише до початку (FR-05)"));
            db.Sessions.Remove(s); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }));

        Write(app.MapPost("/api/v1/sessions/{id:guid}/cancel", async (Guid id, CancelSessionRequest r, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Reason)) return ApiResults.Problem(Error.Validation("training.session.reason_required", "Вкажіть причину скасування"));
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            var res = s!.Cancel(r.Reason.Trim(), DateTimeOffset.UtcNow);
            if (res.IsFailure) return ApiResults.Problem(res.Error!);
            if (await SaveAsync(db, ct) is { } e) return e;
            return Results.Ok(await ToDetailAsync(s, dir, cl, ct));
        }));

        Write(app.MapPost("/api/v1/sessions/{id:guid}/complete", async (Guid id, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            var res = s!.Complete(DateTimeOffset.UtcNow);
            if (res.IsFailure) return ApiResults.Problem(res.Error!);
            if (await SaveAsync(db, ct) is { } e) return e;
            return Results.Ok(await ToDetailAsync(s, dir, cl, ct));
        }));

        Write(app.MapPost("/api/v1/sessions/{id:guid}/copy", async (Guid id, CopySessionRequest r, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, false, ct);
            if (err is not null) return err;
            var copy = CloneSession(s!, s!.MicrocycleId, r.StartsAt);
            db.Sessions.Add(copy); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/sessions/{copy.Id}", await ToDetailAsync(copy, dir, cl, ct));
        }));

        Write(app.MapPost("/api/v1/sessions/copy-week", async (CopyWeekRequest r, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, r.TeamId)) return OutOfScope();
            if (r.From == r.To) return ApiResults.Problem(Error.Validation("training.copy_week.same_week", "Цільовий тиждень має відрізнятися від вихідного"));
            var shift = r.To.DayNumber - r.From.DayNumber;
            var f = new DateTimeOffset(r.From.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero); var t = f.AddDays(7);
            var src = await db.Sessions.AsNoTracking().Include(s => s.Exercises).Include(s => s.Participants)
                .Where(s => s.TeamId == r.TeamId && s.StartsAt >= f && s.StartsAt < t && s.Status != SessionStatus.Cancelled).OrderBy(s => s.StartsAt).ToListAsync(ct);
            if (src.Count == 0) return ApiResults.Problem(Error.Unprocessable("training.copy_week.empty", "У вихідному тижні немає тренувань для копіювання"));
            var source = await db.Microcycles.AsNoTracking().Where(m => m.TeamId == r.TeamId && m.StartDate <= r.From && m.EndDate >= r.From).OrderByDescending(m => m.StartDate).FirstOrDefaultAsync(ct);
            var mc = new Microcycle(r.TeamId, r.To, r.To.AddDays(6), source?.Goal, source?.TemplateOf ?? source?.Id);
            db.Microcycles.Add(mc);
            foreach (var s in src) db.Sessions.Add(CloneSession(s, mc.Id, s.StartsAt.AddDays(shift)));
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/microcycles/{mc.Id}", new CopyWeekResult(mc.Id, src.Count));
        }));

        Write(app.MapPost("/api/v1/sessions/{id:guid}/exercises", async (Guid id, ExerciseInput x, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            if (s!.Status != SessionStatus.Planned || s.Started(DateTimeOffset.UtcNow)) return NotEditable();
            if (ValidateExercise(x) is { } ve) return ApiResults.Problem(ve);
            var ex = ToExercise(x, (s.Exercises.Count == 0 ? 0 : s.Exercises.Max(e => e.Order)) + 1);
            ex.SessionId = s.Id;
            db.Exercises.Add(ex); if (!s.Exercises.Contains(ex)) s.Exercises.Add(ex); s.RecalculateLoad();
            if (await SaveAsync(db, ct) is { } e) return e;
            return Results.Created($"/api/v1/sessions/{s.Id}", ToDto(ex));
        }));

        Write(app.MapPatch("/api/v1/sessions/{id:guid}/exercises/{exerciseId:guid}", async (Guid id, Guid exerciseId, ExerciseInput x, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            if (s!.Status != SessionStatus.Planned || s.Started(DateTimeOffset.UtcNow)) return NotEditable();
            var ex = s.Exercises.FirstOrDefault(e => e.Id == exerciseId);
            if (ex is null) return ApiResults.Problem(Error.NotFound("training.exercise.not_found", "Вправу не знайдено"));
            if (ValidateExercise(x) is { } ve) return ApiResults.Problem(ve);
            ex.Name = x.Name.Trim(); ex.DurationMin = x.DurationMin; ex.Intensity = x.Intensity; ex.PlannedLoad = x.PlannedLoad ?? x.DurationMin * x.Intensity;
            s.RecalculateLoad();
            if (await SaveAsync(db, ct) is { } e) return e;
            return Results.Ok(ToDto(ex));
        }));

        Write(app.MapDelete("/api/v1/sessions/{id:guid}/exercises/{exerciseId:guid}", async (Guid id, Guid exerciseId, ClaimsPrincipal u, TrainingDbContext db, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            if (s!.Status != SessionStatus.Planned || s.Started(DateTimeOffset.UtcNow)) return NotEditable();
            var ex = s.Exercises.FirstOrDefault(e => e.Id == exerciseId);
            if (ex is null) return ApiResults.Problem(Error.NotFound("training.exercise.not_found", "Вправу не знайдено"));
            s.Exercises.Remove(ex); db.Exercises.Remove(ex);
            s.RecalculateLoad();
            if (await SaveAsync(db, ct) is { } e) return e;
            return Results.NoContent();
        }));

        Write(app.MapPut("/api/v1/sessions/{id:guid}/participants", async (Guid id, PutParticipantsRequest r, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            var (s, err) = await LoadSession(id, u, db, true, ct);
            if (err is not null) return err;
            if (s!.Status != SessionStatus.Planned) return NotEditable();
            if (await ApplyParticipants(s, r.Participants, dir, ct) is { } perr) return perr;
            if (await SaveAsync(db, ct) is { } e) return e;
            return Results.Ok(await ToDetailAsync(s, dir, cl, ct));
        }));

        app.MapGet("/api/v1/training/summary", async (ClaimsPrincipal u, TrainingDbContext db, Guid teamId, DateOnly from, DateOnly to, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, teamId)) return OutOfScope();
            var f = new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var t = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            var rows = await db.Sessions.AsNoTracking().Where(s => s.TeamId == teamId && s.StartsAt >= f && s.StartsAt < t).Select(s => new { s.Status, s.DurationMin }).ToListAsync(ct);
            return Results.Ok(new TrainingSummaryDto(teamId, from, to, rows.Count(x => x.Status == SessionStatus.Planned), rows.Count(x => x.Status == SessionStatus.Done),
                rows.Count(x => x.Status == SessionStatus.Cancelled), rows.Where(x => x.Status == SessionStatus.Done).Sum(x => x.DurationMin)));
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Aggregate));

        return app;
    }

    /// <summary>Копіює тренування (вправи, учасників) на новий час як <c>Planned</c>.</summary>
    private static TrainingSession CloneSession(TrainingSession s, Guid? microcycleId, DateTimeOffset startsAt)
    {
        var c = new TrainingSession(s.TeamId, microcycleId, startsAt, s.DurationMin, s.Type, s.PlannedLoad);
        foreach (var e in s.Exercises.OrderBy(e => e.Order))
            c.Exercises.Add(new Exercise { Order = e.Order, Name = e.Name, DurationMin = e.DurationMin, Intensity = e.Intensity, PlannedLoad = e.PlannedLoad });
        foreach (var p in s.Participants) c.Participants.Add(new SessionParticipant { PlayerId = p.PlayerId, Participation = p.Participation });
        return c;
    }

    /// <summary>Синхронізує учасників із запитом; гравці мають належати команді тренування.</summary>
    private static async Task<IResult?> ApplyParticipants(TrainingSession s, IReadOnlyList<ParticipantInput> input, IPlayerDirectory dir, CancellationToken ct)
    {
        var distinct = input.GroupBy(p => p.PlayerId).Select(g => g.Last()).ToList();
        var brief = distinct.Count == 0 ? [] : await dir.GetManyAsync(distinct.Select(p => p.PlayerId).ToList(), ct);
        if (brief.Count != distinct.Count || brief.Any(p => p.TeamId != s.TeamId))
            return ApiResults.Problem(Error.Validation("training.participant.invalid", "Усі учасники мають бути гравцями команди тренування"));
        s.Participants.RemoveAll(p => distinct.All(d => d.PlayerId != p.PlayerId));
        foreach (var d in distinct)
        {
            var ex = s.Participants.FirstOrDefault(p => p.PlayerId == d.PlayerId);
            if (ex is null) s.Participants.Add(new SessionParticipant { SessionId = s.Id, PlayerId = d.PlayerId, Participation = d.Participation });
            else ex.Participation = d.Participation;
        }
        return null;
    }
}

/// <summary>Підключення ендпоїнтів модуля Training.</summary>
public static class TrainingEndpointExtensions
{
    /// <summary>Підключає ендпоїнти тренувань і навантаження.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapTrainingModuleEndpoints(this IEndpointRouteBuilder app) => app.MapTrainingEndpoints().MapLoadImportEndpoints().MapLoadFlagEndpoints();
}
