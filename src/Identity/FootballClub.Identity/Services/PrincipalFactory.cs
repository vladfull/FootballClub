using System.Security.Claims;
using FootballClub.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace FootballClub.Identity.Services;

/// <summary>Формує набір тверджень токена з актуальних даних користувача (ролі й команди підтягуються і при оновленні токена).</summary>
public static class PrincipalFactory
{
    /// <summary>Які твердження потрапляють у токени.</summary>
    /// <param name="c">Твердження.</param>
    public static IEnumerable<string> Destination(Claim c) => c.Type switch
    {
        Claims.Name or Claims.Subject => [Destinations.AccessToken, Destinations.IdentityToken],
        Claims.Role or "team" or "amr" or "locale" => [Destinations.AccessToken, Destinations.IdentityToken],
        Claims.Email => [Destinations.AccessToken, Destinations.IdentityToken],
        _ => [Destinations.AccessToken]
    };

    /// <summary>Будує принципал для видачі токена.</summary>
    /// <param name="users">Менеджер користувачів.</param>
    /// <param name="db">Контекст БД.</param>
    /// <param name="scopeManager">Менеджер scope OpenIddict.</param>
    /// <param name="user">Користувач.</param>
    /// <param name="scopes">Запитані scope.</param>
    /// <param name="mfa">Чи пройдено другий фактор.</param>
    public static async Task<ClaimsPrincipal> BuildAsync(UserManager<ApplicationUser> users, IdentityDb db, IOpenIddictScopeManager scopeManager,
        ApplicationUser user, IEnumerable<string> scopes, bool mfa)
    {
        var id = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        id.SetClaim(Claims.Subject, user.Id.ToString()).SetClaim(Claims.Name, user.UserName).SetClaim(Claims.Email, user.Email)
          .SetClaim("locale", user.Locale);
        id.SetClaims(Claims.Role, [.. await users.GetRolesAsync(user)]);
        id.SetClaims("team", [.. await db.UserTeamAssignments.Where(t => t.UserId == user.Id).Select(t => t.TeamId.ToString()).ToListAsync()]);
        id.SetClaims("amr", mfa ? ["pwd", "mfa"] : ["pwd"]);
        id.SetScopes(scopes);
        id.SetResources(await scopeManager.ListResourcesAsync(id.GetScopes()).ToListAsync());
        id.SetDestinations(Destination);
        return new ClaimsPrincipal(id);
    }
}
