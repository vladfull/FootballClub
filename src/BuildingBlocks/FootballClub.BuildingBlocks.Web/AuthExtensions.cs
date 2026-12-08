using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.BuildingBlocks.Web;

/// <summary>Розширення для підключення автентифікації та службових ендпоїнтів.</summary>
public static class AuthExtensions
{
    /// <summary>JWT bearer з метаданими Identity (сервіси не залежать від реалізації Identity).</summary>
    /// <param name="s">Колекція сервісів.</param>
    /// <param name="cfg">Конфігурація (секції <c>Auth:Authority</c> і необов'язкова <c>Auth:Issuer</c>).</param>
    /// <param name="audience">Очікувана аудиторія токена.</param>
    public static IServiceCollection AddFootballClubAuth(this IServiceCollection s, IConfiguration cfg, string audience)
    {
        s.AddHttpContextAccessor();
        s.AddScoped<FootballClub.BuildingBlocks.Persistence.ICurrentUser, HttpCurrentUser>();
        s.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.Authority = cfg["Auth:Authority"];
            o.Audience = audience;
            o.RequireHttpsMetadata = cfg.GetValue("Auth:RequireHttpsMetadata", !string.Equals(cfg["ASPNETCORE_ENVIRONMENT"], "Development", StringComparison.OrdinalIgnoreCase));
            o.MapInboundClaims = false;
            o.TokenValidationParameters.RoleClaimType = "role";
            if (cfg["Auth:Issuer"] is { Length: > 0 } issuer) o.TokenValidationParameters.ValidIssuer = issuer;
            o.Events = new JwtBearerEvents
            {
                OnMessageReceived = ctx =>
                {
                    if (ctx.Request.Path.StartsWithSegments("/hubs") && ctx.Request.Query["access_token"] is { Count: > 0 } t) ctx.Token = t;
                    return Task.CompletedTask;
                },
            };
        });
        return s.AddFootballClubPolicies();
    }

    /// <summary>
    /// Додає <c>/health/live</c> (процес працює) і <c>/health/ready</c> (доступні залежності, екземпляр не завершує роботу).
    /// Відповідь містить лише назви перевірок і стан, без тексту помилок.
    /// </summary>
    /// <param name="app">Застосунок.</param>
    public static WebApplication MapHealth(this WebApplication app)
    {
        var state = app.Services.GetRequiredService<ShutdownState>();
        var drain = TimeSpan.FromSeconds(app.Configuration.GetValue("Shutdown:DrainSeconds", 0));
        app.Lifetime.ApplicationStopping.Register(() => { state.BeginDrain(); Thread.Sleep(drain); });

        app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = r => r.Tags.Contains(DependencyChecks.Ready),
            ResponseWriter = (ctx, report) => ctx.Response.WriteAsJsonAsync(new
            {
                status = report.Status == HealthStatus.Healthy ? "ready" : "not-ready",
                checks = report.Entries.ToDictionary(e => e.Key, e => e.Value.Status.ToString()),
            }),
        }).AllowAnonymous();
        return app;
    }
}
