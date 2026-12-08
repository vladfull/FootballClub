using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using FootballClub.Ticketing;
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
using Testcontainers.Redis;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.Ticketing.Sales;
using FootballClub.Ticketing.Venue;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests.Infrastructure;

/// <summary>Піднімає PostgreSQL (Testcontainers) і сервіс Ticketing; RabbitMQ у тестах недоступний — обробники викликаються напряму.</summary>
public sealed class TicketingFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7").Build();
    /// <summary>Лист-реєстратор замість SMTP.</summary>
    public RecordingEmailSender Emails { get; } = new();
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:17").WithDatabase("ticketing").Build();

    /// <summary>Рядок підключення до БД.</summary>
    public string Connection => _pg.GetConnectionString();

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await Task.WhenAll(_pg.StartAsync(), _redis.StartAsync());
        Environment.SetEnvironmentVariable("Redis__ConnectionString", _redis.GetConnectionString());
        Environment.SetEnvironmentVariable("Maintenance__WorkerEnabled", "false");
        Environment.SetEnvironmentVariable("ConnectionStrings__Ticketing", Connection);
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
        Environment.SetEnvironmentVariable("Auth__Authority", "http://localhost:1");
        Environment.SetEnvironmentVariable("Ticketing__SeedDemo", "false");
        _ = Server;
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IEmailSender>(Emails);
            services.AddAuthentication(o => { o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName; o.DefaultChallengeScheme = TestAuthHandler.SchemeName; })
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                         (d.ImplementationType?.Name.Contains("OutboxDispatcher") == true || d.ImplementationType?.Name.Contains("RabbitMqConsumer") == true)).ToList())
                services.Remove(d);
        });
    }

    /// <summary>Клієнт від імені користувача (<c>null</c> — анонім).</summary>
    /// <param name="u">Користувач.</param>
    public HttpClient As(TestUser? u)
    {
        var c = CreateClient();
        if (u is null) return c;
        c.DefaultRequestHeaders.Add("X-Test-User", u.Id.ToString());
        c.DefaultRequestHeaders.Add("X-Test-Roles", string.Join(',', u.Roles));
        c.DefaultRequestHeaders.Add("X-Test-Email", $"{u.Id:N}@fans.test");
        return c;
    }

    /// <summary>Клієнт турнікетів: токен client credentials зі scope <c>ticketing.entry</c> (без ролей).</summary>
    public HttpClient Gates()
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Add("X-Test-User", Guid.NewGuid().ToString());
        c.DefaultRequestHeaders.Add("X-Test-Scope", "ticketing.entry");
        return c;
    }

    /// <summary>Виконує дію з контекстом у новій області DI.</summary>
    /// <typeparam name="T">Тип результату.</typeparam>
    /// <param name="f">Дія.</param>
    public async Task<T> WithDb<T>(Func<TicketingDb, Task<T>> f)
    {
        using var scope = Services.CreateScope();
        return await f(scope.ServiceProvider.GetRequiredService<TicketingDb>());
    }

    /// <summary>Виконує дію над сервісом з нової області DI.</summary>
    /// <typeparam name="TService">Тип сервісу.</typeparam>
    /// <param name="f">Дія.</param>
    public async Task WithService<TService>(Func<TService, Task> f) where TService : notnull
    {
        using var scope = Services.CreateScope();
        await f(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>
    /// Імітує Ticketing.Notifier: бере з outbox ще не оброблені запити на сповіщення, викликає обробник і позначає їх обробленими
    /// (RabbitMQ у тестах вимкнено).
    /// </summary>
    public async Task DrainNotificationsAsync()
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TicketingDb>();
        var handler = scope.ServiceProvider.GetRequiredService<NotificationRequestedHandler>();
        var rows = await db.Set<OutboxMessage>().Where(m => m.Type == "ticketing.notification.requested" && m.ProcessedAt == null).ToListAsync();
        foreach (var r in rows)
        {
            await handler.HandleAsync(System.Text.Json.JsonSerializer.Deserialize<NotificationRequested>(r.Payload, EventJson.Options)!, default);
            r.ProcessedAt = DateTimeOffset.UtcNow;
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Значення першої колонки SQL-запиту.</summary>
    /// <param name="sql">Запит.</param>
    public async Task<List<string>> QueryAsync(string sql)
    {
        await using var c = new NpgsqlConnection(Connection);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<string>();
        while (await r.ReadAsync()) list.Add(r.GetValue(0)?.ToString() ?? "");
        return list;
    }

    /// <inheritdoc />
    async Task IAsyncLifetime.DisposeAsync() { await base.DisposeAsync(); await _pg.DisposeAsync(); await _redis.DisposeAsync(); }
}

/// <summary>Допоміжні методи JSON для тестів API.</summary>
public static class Http
{
    /// <summary>Параметри JSON.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Читає тіло як <see cref="JsonElement"/>.</summary>
    /// <param name="r">Відповідь.</param>
    public static async Task<JsonElement> Body(this HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    /// <summary>Надсилає JSON.</summary>
    /// <param name="c">Клієнт.</param>
    /// <param name="method">Метод.</param>
    /// <param name="url">Адреса.</param>
    /// <param name="body">Тіло.</param>
    public static Task<HttpResponseMessage> Send(this HttpClient c, HttpMethod method, string url, object? body = null) =>
        c.SendAsync(new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body, options: Json) });
}

/// <summary>Тестова автентифікація заголовками.</summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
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
        claims.Add(new Claim("email", Request.Headers["X-Test-Email"].ToString()));
        foreach (var sc in Request.Headers["X-Test-Scope"].ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)) claims.Add(new Claim("scope", sc));
        var id = new ClaimsIdentity(claims, SchemeName, "name", "role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(id), SchemeName)));
    }
}

/// <summary>Користувач тестового запиту.</summary>
/// <param name="Id">Ідентифікатор (<c>sub</c>).</param>
/// <param name="Roles">Ролі.</param>
public sealed record TestUser(Guid Id, string[] Roles)
{
    /// <summary>Створює користувача з ролями.</summary>
    /// <param name="roles">Ролі.</param>
    public static TestUser With(params string[] roles) => new(Guid.NewGuid(), roles);
}

/// <summary>Спільна колекція: один PostgreSQL і один екземпляр сервісу.</summary>
[CollectionDefinition(Name)]
public sealed class TicketingCollection : ICollectionFixture<TicketingFactory>
{
    /// <summary>Назва колекції.</summary>
    public const string Name = "ticketing";
}

/// <summary>Тестова відправка пошти: запам'ятовує листи.</summary>
public sealed class RecordingEmailSender : IEmailSender
{
    private readonly object _gate = new();
    private readonly List<(string To, string Subject, string Body)> _sent = [];

    /// <summary>Знімок надісланих листів.</summary>
    public IReadOnlyList<(string To, string Subject, string Body)> Sent { get { lock (_gate) return _sent.ToList(); } }

    /// <inheritdoc />
    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        lock (_gate) _sent.Add((to, subject, body));
        return Task.CompletedTask;
    }
}
