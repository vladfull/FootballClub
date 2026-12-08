using System.Security.Claims;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Identity.Services;

/// <summary>Записує спроби входу в <c>login_audit</c>.</summary>
public class LoginAuditor(IdentityDb db, IHttpContextAccessor http)
{
    /// <summary>Фіксує спробу входу разом з IP та User-Agent.</summary>
    /// <param name="user">Користувач, якщо відомий.</param>
    /// <param name="loginName">Введений логін.</param>
    /// <param name="success">Чи успішна спроба.</param>
    /// <param name="reason">Причина або позначка кроку.</param>
    public async Task WriteAsync(ApplicationUser? user, string loginName, bool success, string? reason = null)
    {
        var ctx = http.HttpContext;
        db.LoginAudits.Add(new LoginAudit
        {
            UserId = user?.Id, LoginName = loginName, Success = success, Reason = reason,
            Ip = ctx?.Connection.RemoteIpAddress?.ToString(), UserAgent = ctx?.Request.Headers.UserAgent.ToString()
        });
        await db.SaveChangesAsync();
    }
}

/// <summary>Політика обов'язкового другого фактора.</summary>
public static class MfaPolicy
{
    /// <summary>Повертає <c>true</c>, якщо хоча б одна з ролей вимагає TOTP.</summary>
    /// <param name="roles">Ролі користувача.</param>
    public static bool IsRequired(IEnumerable<string> roles) => roles.Any(r => Roles.MfaRequired.Contains(r));
}

/// <summary>Початкове наповнення бази Identity: ролі, демо-користувачі, OIDC-клієнти.</summary>
public static class Seeder
{
    /// <summary>Демо-користувачі: по одному на кожну роль.</summary>
    public static readonly (string Email, string Role)[] DemoUsers =
        Roles.All.Select(r => ($"{r.ToLowerInvariant()}@demo.local", r)).ToArray();

    /// <summary>Створює базу, ролі, (у Development) демо-користувачів та OIDC-клієнти.</summary>
    /// <param name="sp">Провайдер сервісів зі scope.</param>
    /// <param name="development">Чи середовище Development.</param>
    public static async Task SeedAsync(IServiceProvider sp, bool development)
    {
        var db = sp.GetRequiredService<IdentityDb>();
        await db.Database.MigrateOrCreateAsync();
        var roleMgr = sp.GetRequiredService<RoleManager<IdentityRole<Guid>>>();
        foreach (var r in Roles.All)
            if (!await roleMgr.RoleExistsAsync(r)) await roleMgr.CreateAsync(new IdentityRole<Guid>(r));

        if (development)
        {
            var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
            foreach (var (email, role) in DemoUsers)
            {
                if (await users.FindByEmailAsync(email) is not null) continue;
                var u = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
                await users.CreateAsync(u, "Demo-password-2026");
                await users.AddToRoleAsync(u, role);
            }
            const string u19Coach = "coach.u19@demo.local";
            if (await users.FindByEmailAsync(u19Coach) is null)
            {
                var u = new ApplicationUser { UserName = u19Coach, Email = u19Coach, EmailConfirmed = true };
                await users.CreateAsync(u, "Demo-password-2026");
                await users.AddToRoleAsync(u, Roles.Coach);
            }
            (string Email, Guid[] Teams)[] assignments =
            [
                ("coach@demo.local", [DemoSeed.FirstTeam]), ("coach.u19@demo.local", [DemoSeed.U19]),
                ("medical@demo.local", [DemoSeed.FirstTeam, DemoSeed.U19]), ("sportsscience@demo.local", [DemoSeed.FirstTeam])
            ];
            foreach (var (email, teams) in assignments)
            {
                var u = await users.FindByEmailAsync(email);
                if (u is null || await db.UserTeamAssignments.AnyAsync(t => t.UserId == u.Id)) continue;
                foreach (var t in teams) db.UserTeamAssignments.Add(new UserTeamAssignment { UserId = u.Id, TeamId = t });
            }
            await db.SaveChangesAsync();
            if (sp.GetRequiredService<IConfiguration>().GetValue<bool>("Seed:E2E")) await SeedE2EAsync(users, db);
        }
        else await BootstrapAdminAsync(sp);
        await OidcClients.SeedAsync(sp);
    }

    /// <summary>
    /// Окремі облікові записи e2e-тестів для ролей з обов'язковим TOTP (лише Development і <c>Seed:E2E=true</c>),
    /// щоб тести не займали автентифікатор демо-користувачів.
    /// </summary>
    /// <param name="users">Менеджер користувачів.</param>
    /// <param name="db">База Identity.</param>
    private static async Task SeedE2EAsync(UserManager<ApplicationUser> users, IdentityDb db)
    {
        foreach (var role in Roles.MfaRequired)
        {
            var email = $"e2e-{role.ToLowerInvariant()}@test.local";
            if (await users.FindByEmailAsync(email) is not null) continue;
            var u = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
            await users.CreateAsync(u, "Demo-password-2026");
            await users.AddToRoleAsync(u, role);
            if (role != Roles.Medical) continue;
            db.UserTeamAssignments.Add(new UserTeamAssignment { UserId = u.Id, TeamId = DemoSeed.FirstTeam });
            db.UserTeamAssignments.Add(new UserTeamAssignment { UserId = u.Id, TeamId = DemoSeed.U19 });
        }
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Перший адміністратор поза Development: створюється з <c>Bootstrap:AdminEmail</c> і <c>Bootstrap:AdminPassword</c>, лише доки
    /// жодного адміністратора немає. TOTP він налаштовує під час першого входу.
    /// </summary>
    /// <param name="sp">Провайдер сервісів.</param>
    private static async Task BootstrapAdminAsync(IServiceProvider sp)
    {
        var cfg = sp.GetRequiredService<IConfiguration>();
        if (cfg["Bootstrap:AdminEmail"] is not { Length: > 0 } email || cfg["Bootstrap:AdminPassword"] is not { Length: > 0 } password) return;
        var users = sp.GetRequiredService<UserManager<ApplicationUser>>();
        if ((await users.GetUsersInRoleAsync(Roles.Admin)).Count > 0) return;
        var admin = new ApplicationUser { UserName = email, Email = email, EmailConfirmed = true };
        var created = await users.CreateAsync(admin, password);
        if (!created.Succeeded) throw new InvalidOperationException("Bootstrap admin: " + string.Join(", ", created.Errors.Select(e => e.Code)));
        await users.AddToRoleAsync(admin, Roles.Admin);
    }

    private static async Task MigrateOrCreateAsync(this Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade f)
    {
        if (f.GetMigrations().Any()) await f.MigrateAsync();
        else await f.EnsureCreatedAsync();
    }
}
