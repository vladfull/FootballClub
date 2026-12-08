using System.Security.Claims;
using System.Text.Json;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Medical.Contracts;
using FootballClub.Core.Modules.Notifications.Contracts;
using FootballClub.Core.Modules.Team.Contracts;
using FootballClub.IntegrationEvents;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FootballClub.Core.Modules.Medical;

/// <summary>Тіло запиту зміни статусу допуску.</summary>
/// <param name="Status">Новий статус.</param>
/// <param name="ReasonPublic">Причина без діагнозу (бачать тренери й директор).</param>
/// <param name="Restrictions">Обмеження (для <c>LimitedClearance</c>).</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
/// <param name="ApprovedBy">Користувач-тренер із фізпідготовки, що погодив перехід <c>IndividualTraining → LimitedClearance</c>.</param>
/// <param name="CaseId">Медичний випадок (за замовчуванням — відкритий випадок гравця).</param>
/// <param name="Reason">Службове пояснення зміни для журналу змін (без діагнозу).</param>
/// <param name="Version">Версія поточного статусу для оптимістичного блокування (0/відсутня для першого запису).</param>
public sealed record ChangeClearanceRequest(ClearanceState Status, string? ReasonPublic, string? Restrictions, DateOnly? ExpectedReturnDate,
    Guid? ApprovedBy, Guid? CaseId, string? Reason, uint? Version);

/// <summary>Статус допуску у відповіді API; діагнозу й медичних записів не містить.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="PlayerName">Прізвище та ім'я.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="Status">Статус допуску.</param>
/// <param name="ReasonPublic">Причина без діагнозу.</param>
/// <param name="Restrictions">Обмеження.</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
/// <param name="ChangedAt">Коли змінено.</param>
/// <param name="Version">Версія.</param>
public sealed record ClearanceDto(Guid PlayerId, string? PlayerName, Guid TeamId, ClearanceState Status, string? ReasonPublic, string? Restrictions,
    DateOnly? ExpectedReturnDate, DateTimeOffset? ChangedAt, uint Version);

/// <summary>Агрегат допуску команди (без імен) для керівництва.</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="Total">Усього гравців.</param>
/// <param name="ByStatus">Кількість за статусами.</param>
public sealed record ClearanceSummaryDto(Guid? TeamId, int Total, IReadOnlyDictionary<string, int> ByStatus);

/// <summary>Ендпоїнти допуску гравців.</summary>
public static class ClearanceEndpoints
{
    /// <summary>Скільки днів відсутності потребує сповіщення спортивного директора.</summary>
    public const int LongAbsenceDays = 21;

    private static ClearanceDto ToDto(PlayerBrief p, ClearanceStatus? s) => s is null
        ? new ClearanceDto(p.Id, p.FullName, p.TeamId, ClearanceState.Cleared, null, null, null, null, 0)
        : new ClearanceDto(p.Id, p.FullName, p.TeamId, s.Status, s.ReasonPublic, s.Restrictions, s.ExpectedReturnDate, s.ChangedAt, s.Version);

    /// <summary>Підключає <c>PUT /api/v1/medical/players/{id}/clearance</c> і <c>GET /api/v1/clearance</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapClearanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPut("/api/v1/medical/players/{id:guid}/clearance", Change).RequireAuthorization(Policies.MedicalWrite);

        app.MapGet("/api/v1/clearance", async (ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, Guid? teamId, CancellationToken ct) =>
        {
            var roles = user.RolesOf();
            if (roles.Count > 0 && roles.All(r => r == Roles.Executive))
                return ApiResults.Problem(Error.Forbidden("medical.aggregate_only", "Керівництву доступні лише агрегати: /api/v1/clearance/summary"));
            var scope = MedicalEndpoints.ScopeOf(user);
            IEnumerable<Guid> teams;
            if (teamId is not null)
            {
                if (scope is not null && !scope.Contains(teamId.Value)) return MedicalEndpoints.OutOfScope();
                teams = [teamId.Value];
            }
            else if (scope is not null) teams = scope;
            else return ApiResults.Problem(Error.Validation("medical.team_required", "Вкажіть teamId"));
            var players = new List<PlayerBrief>();
            foreach (var t in teams) players.AddRange(await dir.ListByTeamAsync(t, ct));
            var ids = players.Select(p => p.Id).ToList();
            var rows = await db.Clearances.AsNoTracking().Where(c => ids.Contains(c.PlayerId)).ToDictionaryAsync(c => c.PlayerId, ct);
            return Results.Ok(players.OrderBy(p => p.FullName).Select(p => ToDto(p, rows.GetValueOrDefault(p.Id))).ToList());
        }).RequireAuthorization(Policies.ClearanceRead);

        app.MapGet("/api/v1/clearance/summary", async (ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir, Guid? teamId, CancellationToken ct) =>
        {
            var scope = MedicalEndpoints.ScopeOf(user);
            if (teamId is not null && scope is not null && !scope.Contains(teamId.Value)) return MedicalEndpoints.OutOfScope();
            if (teamId is null) return ApiResults.Problem(Error.Validation("medical.team_required", "Вкажіть teamId"));
            var players = await dir.ListByTeamAsync(teamId.Value, ct);
            var ids = players.Select(p => p.Id).ToList();
            var rows = await db.Clearances.AsNoTracking().Where(c => ids.Contains(c.PlayerId)).ToDictionaryAsync(c => c.PlayerId, ct);
            var by = Enum.GetNames<ClearanceState>().ToDictionary(n => n, _ => 0);
            foreach (var p in players) by[(rows.GetValueOrDefault(p.Id)?.Status ?? ClearanceState.Cleared).ToString()]++;
            return Results.Ok(new ClearanceSummaryDto(teamId, players.Count, by));
        }).RequireAuthorization(Policies.ClearanceRead);

        return app;
    }

    private static async Task<IResult> Change(Guid id, ChangeClearanceRequest r, ClaimsPrincipal user, MedicalDbContext db, IPlayerDirectory dir,
        ISquadReviewService squads, INotificationSender notifier, IStaffRealtime realtime, ICurrentUser me, ILoggerFactory logs, CancellationToken ct)
    {
        var (player, err) = await MedicalEndpoints.Guard(id, user, dir, ct);
        if (err is not null) return err;
        var row = await db.Clearances.FirstOrDefaultAsync(c => c.PlayerId == id, ct);
        var from = row?.Status ?? ClearanceState.Cleared;

        MedicalCase? openCase;
        if (r.CaseId is { } cid)
        {
            openCase = await db.Cases.FirstOrDefaultAsync(c => c.Id == cid && c.PlayerId == id && c.Status == CaseStatus.Open, ct);
            if (openCase is null) return ApiResults.Problem(Error.Validation("medical.case_mismatch", "Відкритий випадок цього гравця не знайдено"));
        }
        else
        {
            openCase = row?.CaseId is { } linked ? await db.Cases.FirstOrDefaultAsync(c => c.Id == linked && c.Status == CaseStatus.Open, ct) : null;
            openCase ??= await db.Cases.Where(c => c.PlayerId == id && c.Status == CaseStatus.Open).OrderByDescending(c => c.OpenedAt).FirstOrDefaultAsync(ct);
        }

        var approverOk = r.ApprovedBy is { } ap
            && (await dir.StaffAsync("Coaching", ct)).Any(s => s.UserId == ap);
        var eval = ClearanceStateMachine.Evaluate(from, r.Status, new ClearanceContext(openCase, r.Restrictions, r.ApprovedBy, approverOk));
        if (eval.IsFailure) return ApiResults.Problem(eval.Error!);

        var toCleared = r.Status == ClearanceState.Cleared;
        var reasonPublic = toCleared ? null : (string.IsNullOrWhiteSpace(r.ReasonPublic) ? row?.ReasonPublic : r.ReasonPublic.Trim());
        if (!toCleared && string.IsNullOrWhiteSpace(reasonPublic))
            return ApiResults.Problem(Error.Validation("medical.reason_public_required", "Вкажіть причину без діагнозу (reasonPublic)"));
        var expected = toCleared ? null : (r.ExpectedReturnDate ?? openCase?.ExpectedReturnDate ?? row?.ExpectedReturnDate);
        var restrictions = r.Status == ClearanceState.LimitedClearance ? r.Restrictions!.Trim() : null;

        var now = DateTimeOffset.UtcNow;
        var userId = user.UserIdOf() ?? Guid.Empty;
        var changes = JsonSerializer.Serialize(new object[]
        {
            new { field = "status", old = from.ToString(), @new = r.Status.ToString() },
            new { field = "reasonPublic", old = row?.ReasonPublic, @new = reasonPublic },
            new { field = "restrictions", old = row?.Restrictions, @new = restrictions },
            new { field = "expectedReturnDate", old = row?.ExpectedReturnDate?.ToString("yyyy-MM-dd"), @new = expected?.ToString("yyyy-MM-dd") },
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        if (row is null) db.Clearances.Add(row = new ClearanceStatus { PlayerId = id });
        else if (r.Version is { } v && v != 0) db.Entry(row).Property(x => x.Version).OriginalValue = v;
        row.Status = r.Status; row.ReasonPublic = reasonPublic; row.Restrictions = restrictions; row.ExpectedReturnDate = expected;
        row.ApprovedBy = r.Status == ClearanceState.LimitedClearance && from == ClearanceState.IndividualTraining ? r.ApprovedBy : null;
        row.ChangedBy = userId; row.ChangedAt = now; row.CaseId = toCleared ? null : openCase?.Id;
        if (toCleared && openCase is not null) { openCase.Status = CaseStatus.Closed; openCase.ClosedAt = now; }

        db.Set<AuditChangeLogEntry>().Add(new AuditChangeLogEntry
        {
            EntityType = nameof(ClearanceStatus), EntityId = id.ToString(), Action = "StatusChanged", ChangedBy = me.UserId, Changes = changes,
            Reason = string.IsNullOrWhiteSpace(r.Reason) ? reasonPublic ?? me.Reason : r.Reason.Trim(), CorrelationId = me.CorrelationId,
        });
        db.AddOutboxEvent(new ClearanceChanged(Guid.CreateVersion7(), now, Guid.NewGuid(), id, player!.TeamId, r.Status.ToString(), expected));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return MedicalEndpoints.Concurrency(); }
        await db.Entry(row).ReloadAsync(ct);

        await AfterChange(logs.CreateLogger("Medical.Clearance"), player, row, squads, notifier, realtime, dir, ct);
        return Results.Ok(ToDto(player, row));
    }

    /// <summary>
    /// Побічні дії після збереження: позначити заявки <c>NeedsReview</c>, розіслати оновлення в SignalR,
    /// сповістити спортивного директора про довгу відсутність. Збій будь-якої дії не скасовує зміну статусу (вона вже збережена й опублікована через outbox).
    /// </summary>
    private static async Task AfterChange(ILogger log, PlayerBrief player, ClearanceStatus row, ISquadReviewService squads, INotificationSender notifier,
        IStaffRealtime realtime, IPlayerDirectory dir, CancellationToken ct)
    {
        try
        {
            if (row.Status is ClearanceState.NotCleared or ClearanceState.IndividualTraining)
                foreach (var m in await squads.MarkNeedsReviewAsync(player.Id, ct))
                    await realtime.SquadNeedsReviewAsync(new SquadNeedsReviewMessage(m.MatchId, m.SquadId, player.Id, m.TeamId), ct);
            await realtime.ClearanceChangedAsync(new ClearanceChangedMessage(player.Id, player.TeamId, row.Status.ToString(), row.ReasonPublic,
                row.ExpectedReturnDate, row.ChangedAt), ct);
            if (row.ExpectedReturnDate is { } d && d.DayNumber - DateOnly.FromDateTime(DateTime.UtcNow).DayNumber > LongAbsenceDays)
                foreach (var s in (await dir.StaffAsync("Management", ct)).Where(s => s.UserId is not null))
                {
                    await notifier.SendAsync(s.UserId!.Value, "notification.long_absence",
                        new { playerId = player.Id, name = player.FullName, teamId = player.TeamId, status = row.Status.ToString(), expectedReturnDate = d }, ct);
                }
        }
        catch (Exception ex)
        {
            log.LogError(ex, "Побічні дії після зміни допуску гравця {PlayerId} завершились помилкою", player.Id);
        }
    }
}

/// <summary>Реалізація <see cref="IClearanceLookup"/> поверх таблиці <c>clearance_statuses</c>.</summary>
/// <param name="db">Контекст модуля.</param>
internal sealed class ClearanceLookup(MedicalDbContext db) : IClearanceLookup
{
    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, ClearanceState>> GetStatesAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken ct)
    {
        var rows = await db.Clearances.AsNoTracking().Where(c => playerIds.Contains(c.PlayerId)).ToDictionaryAsync(c => c.PlayerId, c => c.Status, ct);
        return playerIds.Distinct().ToDictionary(id => id, id => rows.GetValueOrDefault(id, ClearanceState.Cleared));
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, ClearanceInfo>> GetInfoAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken ct)
    {
        var rows = await db.Clearances.AsNoTracking().Where(c => playerIds.Contains(c.PlayerId))
            .ToDictionaryAsync(c => c.PlayerId, c => new ClearanceInfo(c.Status, c.Restrictions, c.ExpectedReturnDate), ct);
        return playerIds.Distinct().ToDictionary(id => id, id => rows.GetValueOrDefault(id) ?? new ClearanceInfo(ClearanceState.Cleared, null, null));
    }
}
