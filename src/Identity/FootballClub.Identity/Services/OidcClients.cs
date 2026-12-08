using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace FootballClub.Identity.Services;

/// <summary>Реєстрація OIDC-клієнтів і scope.</summary>
public static class OidcClients
{
    /// <summary>Створює scope і клієнтів staff-web, fan-web, gates, core-svc, ticketing-svc, якщо їх ще немає.</summary>
    /// <param name="sp">Провайдер сервісів зі scope.</param>
    public static async Task SeedAsync(IServiceProvider sp)
    {
        var m = sp.GetRequiredService<IOpenIddictApplicationManager>();
        var scopes = sp.GetRequiredService<IOpenIddictScopeManager>();
        foreach (var (name, res) in new[] { ("core.api", "core"), ("analytics.api", "analytics"), ("ticketing.api", "ticketing"), ("ticketing.entry", "ticketing"), ("privacy.internal", "ticketing") })
            if (await scopes.FindByNameAsync(name) is null)
                await scopes.CreateAsync(new OpenIddictScopeDescriptor { Name = name, Resources = { "gateway", res } });

        var cfg = sp.GetRequiredService<IConfiguration>();
        var development = sp.GetRequiredService<IHostEnvironment>().IsDevelopment();
        string Secret(string id) => cfg[$"Clients:Secrets:{id}"]
            ?? (development ? "dev-secret-change-me" : throw new InvalidOperationException($"Clients:Secrets:{id} is not configured"));

        await Spa(m, "staff-web", cfg["Clients:StaffWebOrigin"] ?? "http://localhost:5173",
            ["openid", "profile", "email", "roles", "core.api", "analytics.api", "ticketing.api", "offline_access"]);
        await Spa(m, "fan-web", cfg["Clients:FanWebOrigin"] ?? "http://localhost:5174",
            ["openid", "profile", "email", "ticketing.api", "offline_access"]);
        await Confidential(m, "gates", Secret("gates"), ["ticketing.entry"]);
        await Confidential(m, "core-svc", Secret("core-svc"), ["privacy.internal"]);
        await Confidential(m, "ticketing-svc", Secret("ticketing-svc"), []);
    }

    private static async Task Spa(IOpenIddictApplicationManager m, string id, string origin, string[] scopes)
    {
        if (await m.FindByClientIdAsync(id) is { } existing)
        {
            var cur = new OpenIddictApplicationDescriptor();
            await m.PopulateAsync(cur, existing);
            var missing = scopes.Select(s => $"scp:{s}").Where(p => !cur.Permissions.Contains(p)).ToList();
            if (missing.Count > 0) { foreach (var p in missing) cur.Permissions.Add(p); await m.UpdateAsync(existing, cur); }
            return;
        }
        var d = new OpenIddictApplicationDescriptor
        {
            ClientId = id, ClientType = ClientTypes.Public, ConsentType = ConsentTypes.Implicit, DisplayName = id,
            RedirectUris = { new Uri($"{origin}/callback") },
            PostLogoutRedirectUris = { new Uri(origin) },
            Permissions =
            {
                Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.EndSession,
                Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                Permissions.ResponseTypes.Code
            },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange }
        };
        foreach (var s in scopes) d.Permissions.Add(s is "openid" or "profile" or "email" or "roles" or "offline_access" ? $"scp:{s}" : $"scp:{s}");
        await m.CreateAsync(d);
    }

    private static async Task Confidential(IOpenIddictApplicationManager m, string id, string secret, string[] scopes)
    {
        if (await m.FindByClientIdAsync(id) is { } existing)
        {
            var cur = new OpenIddictApplicationDescriptor();
            await m.PopulateAsync(cur, existing);
            var missing = scopes.Select(s => $"scp:{s}").Where(p => !cur.Permissions.Contains(p)).ToList();
            if (missing.Count > 0) { foreach (var p in missing) cur.Permissions.Add(p); await m.UpdateAsync(existing, cur); }
            return;
        }
        var d = new OpenIddictApplicationDescriptor
        {
            ClientId = id, ClientSecret = secret, ClientType = ClientTypes.Confidential,
            Permissions = { Permissions.Endpoints.Token, Permissions.GrantTypes.ClientCredentials }
        };
        foreach (var s in scopes) d.Permissions.Add($"scp:{s}");
        await m.CreateAsync(d);
    }
}
