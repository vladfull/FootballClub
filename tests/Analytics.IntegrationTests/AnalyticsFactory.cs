using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using FootballClub.Analytics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Testcontainers.PostgreSql;
using Xunit;

namespace FootballClub.Analytics.IntegrationTests;

/// <summary>PostgreSQL (Testcontainers) + сервіс Analytics; RabbitMQ вимкнено — обробники викликаються напряму.</summary>
public sealed class AnalyticsFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:17").WithDatabase("analytics").Build();

    /// <summary>Рядок підключення.</summary>
    public string Connection => _pg.GetConnectionString();

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Environment.SetEnvironmentVariable("ConnectionStrings__Analytics", Connection);
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
        Environment.SetEnvironmentVariable("Auth__Authority", "http://localhost:1");
        _ = Server;
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication(o => { o.DefaultAuthenticateScheme = TestAuth.SchemeName; o.DefaultChallengeScheme = TestAuth.SchemeName; })
                .AddScheme<AuthenticationSchemeOptions, TestAuth>(TestAuth.SchemeName, _ => { });
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                         (d.ImplementationType?.Name.Contains("OutboxDispatcher") == true || d.ImplementationType?.Name.Contains("RabbitMqConsumer") == true)).ToList())
                services.Remove(d);
        });
    }

    /// <summary>Клієнт від імені користувача з ролями, командами та MFA.</summary>
    /// <param name="roles">Ролі.</param>
    /// <param name="teams">Команди.</param>
    /// <param name="mfa">Чи є amr=mfa.</param>
    public HttpClient As(string[] roles, Guid[]? teams = null, bool mfa = true)
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Add("X-Test-User", Guid.NewGuid().ToString());
        c.DefaultRequestHeaders.Add("X-Test-Roles", string.Join(',', roles));
        c.DefaultRequestHeaders.Add("X-Test-Teams", string.Join(',', teams ?? []));
        if (mfa) c.DefaultRequestHeaders.Add("X-Test-Mfa", "1");
        return c;
    }

    /// <summary>Виконує дію над обробниками проєкцій у новій області DI.</summary>
    /// <param name="f">Дія.</param>
    public async Task Handle(Func<ProjectionHandlers, Task> f)
    {
        using var scope = Services.CreateScope();
        await f(new ProjectionHandlers(scope.ServiceProvider.GetRequiredService<AnalyticsDb>()));
    }

    /// <summary>Виконує дію з контекстом.</summary>
    /// <typeparam name="T">Тип результату.</typeparam>
    /// <param name="f">Дія.</param>
    public async Task<T> WithDb<T>(Func<AnalyticsDb, Task<T>> f)
    {
        using var scope = Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<AnalyticsDb>());
    }

    /// <summary>Усі текстові значення всіх таблиць схеми public (для перевірки відсутності персональних даних).</summary>
    public async Task<List<string>> ColumnNamesAsync()
    {
        await using var c = new NpgsqlConnection(Connection);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("select table_name||'.'||column_name from information_schema.columns where table_schema='public'", c);
        await using var r = await cmd.ExecuteReaderAsync();
        var l = new List<string>();
        while (await r.ReadAsync()) l.Add(r.GetString(0));
        return l;
    }

    /// <inheritdoc />
    async Task IAsyncLifetime.DisposeAsync() { await base.DisposeAsync(); await _pg.DisposeAsync(); }
}

/// <summary>Тестова автентифікація заголовками.</summary>
public sealed class TestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>Назва схеми.</summary>
    public const string SchemeName = "Test";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-User", out var user)) return Task.FromResult(AuthenticateResult.NoResult());
        var claims = new List<Claim> { new("sub", user.ToString()) };
        foreach (var r in Request.Headers["X-Test-Roles"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)) claims.Add(new Claim("role", r));
        foreach (var t in Request.Headers["X-Test-Teams"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)) claims.Add(new Claim("team", t));
        if (Request.Headers["X-Test-Mfa"] == "1") { claims.Add(new Claim("amr", "pwd")); claims.Add(new Claim("amr", "mfa")); }
        var id = new ClaimsIdentity(claims, SchemeName, "name", "role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(id), SchemeName)));
    }
}

/// <summary>Спільна колекція тестів.</summary>
[CollectionDefinition(Name)]
public sealed class AnalyticsCollection : ICollectionFixture<AnalyticsFactory>
{
    /// <summary>Назва колекції.</summary>
    public const string Name = "analytics";
}

/// <summary>Допоміжні методи JSON.</summary>
public static class Json
{
    /// <summary>Читає тіло відповіді.</summary>
    /// <param name="r">Відповідь.</param>
    public static async Task<JsonElement> Body(this HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
}
