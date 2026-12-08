using FootballClub.BuildingBlocks.Web;
using FootballClub.Identity.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Validation.AspNetCore;

namespace FootballClub.Identity.Services;

/// <summary>Тіло запиту анонімізації облікового запису.</summary>
/// <param name="Pseudonym">Псевдонім.</param>
public sealed record AnonymizeUserRequest(string Pseudonym);

/// <summary>Внутрішні API персональних даних облікових записів для Core; доступні лише сервісному клієнту зі scope <c>privacy.internal</c> і не віддаються шлюзом.</summary>
public static class PrivacyEndpoints
{
    private static readonly AuthorizeAttribute Internal = new(Policies.PrivacyInternal)
    { AuthenticationSchemes = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme };

    /// <summary>Мапить <c>/internal/v1/privacy/*</c>.</summary>
    /// <param name="app">Застосунок.</param>
    public static WebApplication MapPrivacyEndpoints(this WebApplication app)
    {
        var g = app.MapGroup("/internal/v1/privacy").RequireAuthorization(Internal);

        g.MapGet("subjects/{id:guid}/export", async (Guid id, IdentityDb db, UserManager<ApplicationUser> um, CancellationToken ct) =>
        {
            if (await um.FindByIdAsync(id.ToString()) is not { } u) return Results.NotFound();
            var roles = await um.GetRolesAsync(u);
            var teams = await db.UserTeamAssignments.AsNoTracking().Where(t => t.UserId == id).Select(t => t.TeamId).ToListAsync(ct);
            var logins = await db.LoginAudits.AsNoTracking().Where(l => l.UserId == id).OrderBy(l => l.At).Take(500)
                .Select(l => new { l.At, l.Success, l.Ip, l.UserAgent, l.Reason }).ToListAsync(ct);
            return Results.Ok(new
            {
                account = new { u.Id, u.Email, u.UserName, u.PhoneNumber, u.Locale, u.IsActive, u.EmailConfirmed, twoFactorEnabled = u.TwoFactorEnabled },
                roles, teamIds = teams, logins,
            });
        });

        g.MapPost("subjects/{id:guid}/anonymize", async (Guid id, AnonymizeUserRequest body, IdentityDb db, UserManager<ApplicationUser> um,
            IOpenIddictTokenManager tokens, CancellationToken ct) =>
        {
            if (await um.FindByIdAsync(id.ToString()) is not { } u) return Results.NotFound();
            var email = $"{body.Pseudonym}@anonymized.invalid";
            if (u.Email == email) return Results.Ok(new { changed = 0 });
            u.UserName = email; u.NormalizedUserName = email.ToUpperInvariant(); u.Email = email; u.NormalizedEmail = email.ToUpperInvariant();
            u.PhoneNumber = null; u.IsActive = false; u.PasswordHash = null; u.TwoFactorEnabled = false;
            u.LockoutEnabled = true; u.LockoutEnd = DateTimeOffset.MaxValue;
            await um.UpdateAsync(u);
            await um.RemoveAuthenticationTokenAsync(u, "[AspNetUserStore]", "AuthenticatorKey");
            await um.UpdateSecurityStampAsync(u);
            foreach (var l in await db.LoginAudits.Where(x => x.UserId == id).ToListAsync(ct)) { l.LoginName = body.Pseudonym; l.Ip = null; l.UserAgent = null; }
            db.ChangeLog.Add(new IdentityChangeLog { EntityId = id.ToString(), Action = "Anonymized", Changes = "[{\"field\":\"personalFields\",\"old\":\"***\",\"new\":\"***\"}]" });
            await db.SaveChangesAsync(ct);
            await AdminEndpoints.RevokeTokensAsync(tokens, id);
            return Results.Ok(new { changed = 1 });
        });
        return app;
    }
}
