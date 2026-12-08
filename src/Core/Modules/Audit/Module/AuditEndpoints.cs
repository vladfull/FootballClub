using System.Text.Json;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Audit;

/// <summary>Запис журналу змін у відповіді API.</summary>
/// <param name="Id">Ідентифікатор запису.</param>
/// <param name="EntityType">Тип сутності.</param>
/// <param name="EntityId">Ідентифікатор сутності.</param>
/// <param name="Action">Дія.</param>
/// <param name="ChangedBy">Автор зміни.</param>
/// <param name="ChangedAt">Момент зміни.</param>
/// <param name="Changes">Масив змін <c>[{field, old, new}]</c>.</param>
/// <param name="Reason">Причина зміни.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
public sealed record ChangeLogItem(Guid Id, string EntityType, string EntityId, string Action, Guid? ChangedBy,
    DateTimeOffset ChangedAt, JsonElement Changes, string? Reason, string? CorrelationId);

/// <summary>Запис журналу доступу у відповіді API.</summary>
/// <param name="Id">Ідентифікатор запису.</param>
/// <param name="UserId">Користувач.</param>
/// <param name="ResourceType">Тип ресурсу.</param>
/// <param name="ResourceId">Ідентифікатор ресурсу.</param>
/// <param name="Action">Дія.</param>
/// <param name="At">Момент доступу.</param>
/// <param name="Ip">IP-адреса.</param>
public sealed record AccessLogItem(Guid Id, Guid? UserId, string ResourceType, string? ResourceId, string Action, DateTimeOffset At, string? Ip);

/// <summary>Ендпоїнти читання журналів аудиту. Записи змінити через API неможливо.</summary>
public static class AuditEndpoints
{
    /// <summary>Префікси типів сутностей, що містять медичні дані: журнал за ними бачить лише Medical.</summary>
    private static readonly string[] MedicalPrefixes = ["Medical", "Clearance"];

    /// <summary>Типи сутностей, доступні ролі для читання журналу (п. «Журнал змін» матриці доступу).</summary>
    private static readonly Dictionary<string, string[]> RoleEntities = new()
    {
        ["Coach"] = ["Player", "Match", "MatchSquad", "TrainingSession", "Microcycle"],
        ["Medical"] = ["Player"],
        ["Legal"] = ["Player", "StaffMember", "Contract", "Transfer"],
        ["TicketManager"] = ["Match", "SaleEvent"],
    };

    /// <summary>Чи може користувач з даними ролями бачити журнал за типом сутності.</summary>
    /// <param name="roles">Ролі користувача.</param>
    /// <param name="entityType">Тип сутності.</param>
    public static bool CanSee(IReadOnlyCollection<string> roles, string entityType)
    {
        if (entityType == "ClearanceStatus") return roles.Any(r => r is "Medical" or "Admin" or "SportingDirector" or "Coach");
        var medical = MedicalPrefixes.Any(p => entityType.StartsWith(p, StringComparison.Ordinal));
        if (medical) return roles.Contains("Medical");
        return roles.Contains("Admin") || roles.Contains("SportingDirector")
               || roles.Any(r => RoleEntities.TryGetValue(r, out var t) && t.Contains(entityType));
    }

    /// <summary>Підключає <c>GET /api/v1/audit/changes</c> і <c>GET /api/v1/audit/access</c>.</summary>
    /// <param name="app">Маршрутизатор застосунку.</param>
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/audit/changes", async (HttpContext http, AuditDbContext db, string? entityType, string? entityId,
            DateTimeOffset? from, DateTimeOffset? to, Guid? userId, int? page, int? pageSize, CancellationToken ct) =>
        {
            var roles = http.User.RolesOf();
            var q = db.Set<AuditChangeLogEntry>().AsNoTracking().AsQueryable();
            if (entityType is not null)
            {
                if (!CanSee(roles, entityType)) return Results.Forbid();
                q = q.Where(x => x.EntityType == entityType);
            }
            else
            {
                var all = await db.Set<AuditChangeLogEntry>().Select(x => x.EntityType).Distinct().ToListAsync(ct);
                var allowed = all.Where(t => CanSee(roles, t)).ToList();
                q = q.Where(x => allowed.Contains(x.EntityType));
            }
            if (entityId is not null) q = q.Where(x => x.EntityId == entityId);
            if (from is not null) q = q.Where(x => x.ChangedAt >= from);
            if (to is not null) q = q.Where(x => x.ChangedAt <= to);
            if (userId is not null) q = q.Where(x => x.ChangedBy == userId);
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(x => x.ChangedAt).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            var items = rows.Select(x => new ChangeLogItem(x.Id, x.EntityType, x.EntityId, x.Action, x.ChangedBy, x.ChangedAt,
                JsonDocument.Parse(x.Changes).RootElement.Clone(), x.Reason, x.CorrelationId)).ToList();
            return Results.Ok(new PagedResult<ChangeLogItem>(items, p, ps, total));
        }).RequireAuthorization(Policies.AuditRead);

        app.MapGet("/api/v1/players/{id:guid}/history", async (Guid id, HttpContext http, AuditDbContext db, IPlayerAccessService access,
            int? page, int? pageSize, CancellationToken ct) =>
        {
            var roles = http.User.RolesOf();
            if (!CanSee(roles, "Player") || !await access.CanReadAsync(roles, http.User.TeamsOf(), id, ct)) return Results.NotFound();
            var withClearance = CanSee(roles, "ClearanceStatus");
            var key = id.ToString();
            var q = db.Set<AuditChangeLogEntry>().AsNoTracking()
                .Where(x => x.EntityId == key && (x.EntityType == "Player" || (withClearance && x.EntityType == "ClearanceStatus")));
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(x => x.ChangedAt).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            var items = rows.Select(x => new ChangeLogItem(x.Id, x.EntityType, x.EntityId, x.Action, x.ChangedBy, x.ChangedAt,
                JsonDocument.Parse(x.Changes).RootElement.Clone(), x.Reason, x.CorrelationId)).ToList();
            return Results.Ok(new PagedResult<ChangeLogItem>(items, p, ps, total));
        }).RequireAuthorization(Policies.AuditRead);

        app.MapGet("/api/v1/audit/access", async (AuditDbContext db, string? resourceType, string? resourceId, DateTimeOffset? from,
            DateTimeOffset? to, Guid? userId, int? page, int? pageSize, CancellationToken ct) =>
        {
            var q = db.Set<AuditAccessLogEntry>().AsNoTracking().AsQueryable();
            if (resourceType is not null) q = q.Where(x => x.ResourceType == resourceType);
            if (resourceId is not null) q = q.Where(x => x.ResourceId == resourceId);
            if (from is not null) q = q.Where(x => x.At >= from);
            if (to is not null) q = q.Where(x => x.At <= to);
            if (userId is not null) q = q.Where(x => x.UserId == userId);
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var items = await q.OrderByDescending(x => x.At).Skip((p - 1) * ps).Take(ps)
                .Select(x => new AccessLogItem(x.Id, x.UserId, x.ResourceType, x.ResourceId, x.Action, x.At, x.Ip)).ToListAsync(ct);
            return Results.Ok(new PagedResult<AccessLogItem>(items, p, ps, total));
        }).RequireAuthorization(Policies.AdminOnly);
        return app;
    }
}
