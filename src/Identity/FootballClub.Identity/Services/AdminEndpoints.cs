using System.Text.Json;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Identity.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;

namespace FootballClub.Identity.Services;

/// <summary>Тіло запиту створення користувача.</summary>
/// <param name="Email">Email (він же логін).</param>
/// <param name="Password">Початковий пароль (не менше 12 символів).</param>
/// <param name="Roles">Ролі.</param>
/// <param name="TeamIds">Команди, до яких прив'язаний користувач.</param>
/// <param name="Locale">Мова інтерфейсу (<c>uk</c>/<c>en</c>).</param>
public sealed record CreateUserRequest(string Email, string Password, string[]? Roles, Guid[]? TeamIds, string? Locale);

/// <summary>Нові ролі користувача.</summary>
/// <param name="Roles">Повний перелік ролей.</param>
/// <param name="Reason">Причина зміни.</param>
public sealed record SetRolesRequest(string[] Roles, string? Reason);

/// <summary>Нові команди користувача.</summary>
/// <param name="TeamIds">Повний перелік команд.</param>
/// <param name="Reason">Причина зміни.</param>
public sealed record SetTeamsRequest(Guid[] TeamIds, string? Reason);

/// <summary>Причина дії (деактивація, активація, розблокування).</summary>
/// <param name="Reason">Причина.</param>
public sealed record ReasonRequest(string? Reason);

/// <summary>Користувач у відповідях адміністративного API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Email">Email.</param>
/// <param name="Locale">Мова.</param>
/// <param name="IsActive">Чи активний.</param>
/// <param name="LockedUntil">Кінець блокування, якщо діє.</param>
/// <param name="TwoFactorEnabled">Чи налаштовано TOTP.</param>
/// <param name="Roles">Ролі.</param>
/// <param name="TeamIds">Команди.</param>
public sealed record AdminUserDto(Guid Id, string Email, string Locale, bool IsActive, DateTimeOffset? LockedUntil,
    bool TwoFactorEnabled, string[] Roles, Guid[] TeamIds);

/// <summary>Адміністративний API користувачів, ролей і команд; доступний лише ролі Admin з MFA.</summary>
public static class AdminEndpoints
{
    private static readonly AuthorizeAttribute AdminOnly = new(Policies.AdminOnly)
    { AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme };

    /// <summary>Реєструє ендпоїнти <c>/api/v1/admin/*</c>.</summary>
    /// <param name="app">Застосунок.</param>
    public static WebApplication MapAdminEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/api/v1/admin").RequireAuthorization(AdminOnly);

        g.MapGet("/roles", () => Results.Ok(new { roles = Roles.All, mfaRequired = Roles.MfaRequired }));

        g.MapGet("/users", async (IdentityDb db, UserManager<ApplicationUser> um, string? q, string? role, bool? active, int? page, int? pageSize) =>
        {
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var query = db.Users.AsQueryable();
            if (!string.IsNullOrWhiteSpace(q)) query = query.Where(u => EF.Functions.ILike(u.Email!, $"%{q}%"));
            if (active is { } a) query = query.Where(u => u.IsActive == a);
            if (!string.IsNullOrEmpty(role))
                query = query.Where(u => db.UserRoles.Any(ur => ur.UserId == u.Id && db.Roles.Any(r => r.Id == ur.RoleId && r.Name == role)));
            var total = await query.CountAsync();
            var users = await query.OrderBy(u => u.Email).Skip((p - 1) * ps).Take(ps).ToListAsync();
            var items = new List<AdminUserDto>();
            foreach (var u in users) items.Add(await ToDtoAsync(db, um, u));
            return Results.Ok(new PagedResult<AdminUserDto>(items, p, ps, total));
        });

        g.MapGet("/users/{id:guid}", async (Guid id, IdentityDb db, UserManager<ApplicationUser> um) =>
            await um.FindByIdAsync(id.ToString()) is { } u ? Results.Ok(await ToDtoAsync(db, um, u)) : NotFound());

        g.MapPost("/users", async (CreateUserRequest r, HttpContext ctx, IdentityDb db, UserManager<ApplicationUser> um, RoleManager<IdentityRole<Guid>> rm) =>
        {
            if (string.IsNullOrWhiteSpace(r.Email) || !r.Email.Contains('@'))
                return ApiResults.Problem(Error.Validation("identity.email_invalid", "Некоректний email"));
            var roles = (r.Roles ?? []).Distinct().ToArray();
            if (roles.Except(Roles.All).Any())
                return ApiResults.Problem(Error.Validation("identity.role_unknown", "Невідома роль"));
            if (await um.FindByEmailAsync(r.Email) is not null)
                return ApiResults.Problem(Error.Conflict("identity.email_taken", "Користувач з таким email уже існує"));
            var locale = r.Locale is "uk" or "en" ? r.Locale : "uk";
            var user = new ApplicationUser { UserName = r.Email, Email = r.Email, EmailConfirmed = true, Locale = locale, LockoutEnabled = true };
            var created = await um.CreateAsync(user, r.Password ?? "");
            if (!created.Succeeded)
                return ApiResults.Problem(Error.Validation("identity.password_invalid", string.Join("; ", created.Errors.Select(e => e.Description))));
            if (roles.Length > 0) await um.AddToRolesAsync(user, roles);
            foreach (var t in (r.TeamIds ?? []).Distinct()) db.UserTeamAssignments.Add(new UserTeamAssignment { UserId = user.Id, TeamId = t });
            db.ChangeLog.Add(Log(ctx, user.Id, "Created", null, new[]
            {
                new Change("email", null, r.Email), new Change("roles", null, string.Join(",", roles)),
                new Change("teams", null, string.Join(",", r.TeamIds ?? []))
            }));
            await db.SaveChangesAsync();
            return Results.Created($"/api/v1/admin/users/{user.Id}", await ToDtoAsync(db, um, user));
        });

        g.MapPut("/users/{id:guid}/roles", async (Guid id, SetRolesRequest r, HttpContext ctx, IdentityDb db, UserManager<ApplicationUser> um,
            IOpenIddictTokenManager tokens) =>
        {
            if (await um.FindByIdAsync(id.ToString()) is not { } user) return NotFound();
            var roles = r.Roles.Distinct().ToArray();
            if (roles.Except(Roles.All).Any())
                return ApiResults.Problem(Error.Validation("identity.role_unknown", "Невідома роль"));
            var current = (await um.GetRolesAsync(user)).ToArray();
            if (current.Contains(Roles.Admin) && !roles.Contains(Roles.Admin) && await LastAdminAsync(um, user))
                return ApiResults.Problem(Error.Conflict("identity.last_admin", "Не можна зняти роль Admin в останнього адміністратора"));
            await um.RemoveFromRolesAsync(user, current.Except(roles));
            await um.AddToRolesAsync(user, roles.Except(current));
            if (!current.OrderBy(x => x).SequenceEqual(roles.OrderBy(x => x)))
            {
                db.ChangeLog.Add(Log(ctx, id, "RolesChanged", r.Reason,
                    [new Change("roles", string.Join(",", current), string.Join(",", roles))]));
                await db.SaveChangesAsync();
                await RevokeTokensAsync(tokens, id);
            }
            return Results.Ok(await ToDtoAsync(db, um, user));
        });

        g.MapPut("/users/{id:guid}/teams", async (Guid id, SetTeamsRequest r, HttpContext ctx, IdentityDb db, UserManager<ApplicationUser> um,
            IOpenIddictTokenManager tokens) =>
        {
            if (await um.FindByIdAsync(id.ToString()) is not { } user) return NotFound();
            var wanted = r.TeamIds.Distinct().ToArray();
            var current = await db.UserTeamAssignments.Where(t => t.UserId == id).ToListAsync();
            var old = current.Select(t => t.TeamId).Order().ToArray();
            if (!old.SequenceEqual(wanted.Order()))
            {
                db.UserTeamAssignments.RemoveRange(current.Where(t => !wanted.Contains(t.TeamId)));
                foreach (var t in wanted.Except(old)) db.UserTeamAssignments.Add(new UserTeamAssignment { UserId = id, TeamId = t });
                db.ChangeLog.Add(Log(ctx, id, "TeamsChanged", r.Reason,
                    [new Change("teams", string.Join(",", old), string.Join(",", wanted))]));
                await db.SaveChangesAsync();
                await RevokeTokensAsync(tokens, id);
            }
            return Results.Ok(await ToDtoAsync(db, um, user));
        });

        g.MapPost("/users/{id:guid}/deactivate", async (Guid id, ReasonRequest? r, HttpContext ctx, IdentityDb db, UserManager<ApplicationUser> um,
            IOpenIddictTokenManager tokens) =>
        {
            if (await um.FindByIdAsync(id.ToString()) is not { } user) return NotFound();
            if (id == ctx.User.UserIdOf())
                return ApiResults.Problem(Error.Conflict("identity.self_deactivate", "Не можна деактивувати власний обліковий запис"));
            if (user.IsActive && await um.IsInRoleAsync(user, Roles.Admin) && await LastAdminAsync(um, user))
                return ApiResults.Problem(Error.Conflict("identity.last_admin", "Не можна деактивувати останнього адміністратора"));
            if (user.IsActive)
            {
                user.IsActive = false;
                await um.UpdateAsync(user);
                db.ChangeLog.Add(Log(ctx, id, "Deactivated", r?.Reason, [new Change("isActive", "true", "false")]));
                await db.SaveChangesAsync();
                await RevokeTokensAsync(tokens, id);
            }
            return Results.Ok(await ToDtoAsync(db, um, user));
        });

        g.MapPost("/users/{id:guid}/activate", async (Guid id, ReasonRequest? r, HttpContext ctx, IdentityDb db, UserManager<ApplicationUser> um) =>
        {
            if (await um.FindByIdAsync(id.ToString()) is not { } user) return NotFound();
            if (!user.IsActive)
            {
                user.IsActive = true;
                await um.UpdateAsync(user);
                db.ChangeLog.Add(Log(ctx, id, "Activated", r?.Reason, [new Change("isActive", "false", "true")]));
                await db.SaveChangesAsync();
            }
            return Results.Ok(await ToDtoAsync(db, um, user));
        });

        g.MapPost("/users/{id:guid}/unlock", async (Guid id, ReasonRequest? r, HttpContext ctx, IdentityDb db, UserManager<ApplicationUser> um) =>
        {
            if (await um.FindByIdAsync(id.ToString()) is not { } user) return NotFound();
            await um.SetLockoutEndDateAsync(user, null);
            await um.ResetAccessFailedCountAsync(user);
            db.ChangeLog.Add(Log(ctx, id, "Unlocked", r?.Reason, []));
            await db.SaveChangesAsync();
            return Results.Ok(await ToDtoAsync(db, um, user));
        });

        g.MapGet("/login-audit", async (IdentityDb db, Guid? userId, string? login, bool? success, DateTimeOffset? from, DateTimeOffset? to,
            int? page, int? pageSize) =>
        {
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var q = db.LoginAudits.AsQueryable();
            if (userId is { } u) q = q.Where(x => x.UserId == u);
            if (!string.IsNullOrWhiteSpace(login)) q = q.Where(x => EF.Functions.ILike(x.LoginName, $"%{login}%"));
            if (success is { } s) q = q.Where(x => x.Success == s);
            if (from is { } f) q = q.Where(x => x.At >= f);
            if (to is { } t) q = q.Where(x => x.At <= t);
            var total = await q.CountAsync();
            var items = await q.OrderByDescending(x => x.At).Skip((p - 1) * ps).Take(ps).ToListAsync();
            return Results.Ok(new PagedResult<LoginAudit>(items, p, ps, total));
        });

        g.MapGet("/identity-changes", async (IdentityDb db, Guid? userId, int? page, int? pageSize) =>
        {
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var q = db.ChangeLog.AsQueryable();
            if (userId is { } u) q = q.Where(x => x.EntityId == u.ToString());
            var total = await q.CountAsync();
            var rows = await q.OrderByDescending(x => x.ChangedAt).Skip((p - 1) * ps).Take(ps).ToListAsync();
            var items = rows.Select(x => new
            {
                x.Id, x.EntityType, x.EntityId, x.Action, x.ChangedBy, x.ChangedAt, x.Reason,
                Changes = JsonDocument.Parse(x.Changes).RootElement
            }).ToList();
            return Results.Ok(new PagedResult<object>(items, p, ps, total));
        });
        return app;
    }

    /// <summary>Відкликає всі токени користувача. Пакетний <c>RevokeBySubjectAsync</c> з OpenIddict 7.0 несумісний з EF Core 10 (<c>SetPropertyCalls</c>), тому відкликання поштучне.</summary>
    internal static async Task RevokeTokensAsync(IOpenIddictTokenManager tokens, Guid userId)
    {
        await foreach (var t in tokens.FindBySubjectAsync(userId.ToString())) await tokens.TryRevokeAsync(t);
    }

    private sealed record Change(string Field, string? Old, string? New);

    private static IResult NotFound() => ApiResults.Problem(Error.NotFound("identity.user_not_found", "Користувача не знайдено"));

    private static IdentityChangeLog Log(HttpContext ctx, Guid userId, string action, string? reason, IEnumerable<Change> changes) => new()
    {
        EntityId = userId.ToString(), Action = action, ChangedBy = ctx.User.UserIdOf(), Reason = reason,
        Changes = JsonSerializer.Serialize(changes.Select(c => new { field = c.Field, old = c.Old, @new = c.New }))
    };

    private static async Task<bool> LastAdminAsync(UserManager<ApplicationUser> um, ApplicationUser user) =>
        (await um.GetUsersInRoleAsync(Roles.Admin)).Count(a => a.IsActive && a.Id != user.Id) == 0;

    private static async Task<AdminUserDto> ToDtoAsync(IdentityDb db, UserManager<ApplicationUser> um, ApplicationUser u) =>
        new(u.Id, u.Email ?? "", u.Locale, u.IsActive, u.LockoutEnd > DateTimeOffset.UtcNow ? u.LockoutEnd : null, u.TwoFactorEnabled,
            [.. (await um.GetRolesAsync(u)).Order()],
            [.. await db.UserTeamAssignments.Where(t => t.UserId == u.Id).Select(t => t.TeamId).ToListAsync()]);
}
