using FootballClub.Core.Host;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Xunit;

namespace FootballClub.Core.IntegrationTests.Infrastructure;

/// <summary>Піднімає PostgreSQL (Testcontainers) і Core у режимі Development: міграції застосовуються при старті.</summary>
public sealed class CoreFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Підміна доступу до Ticketing/Identity.</summary>
    public FakeRemotePersonalData Remote { get; } = new();

    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:17").WithDatabase("core").Build();

    /// <summary>Рядок підключення власника схем.</summary>
    public string OwnerConnection => _pg.GetConnectionString();

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Environment.SetEnvironmentVariable("ConnectionStrings__Core", OwnerConnection);
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
        Environment.SetEnvironmentVariable("Auth__Authority", "http://localhost:1");
        Environment.SetEnvironmentVariable("Encryption__ActiveKeyId", "t1");
        Environment.SetEnvironmentVariable("Encryption__Keys__t1", Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray()));
        Environment.SetEnvironmentVariable("Encryption__Keys__t0", Convert.ToBase64String(Enumerable.Range(101, 32).Select(i => (byte)i).ToArray()));
        Environment.SetEnvironmentVariable("Privacy__WorkerEnabled", "false");
        Environment.SetEnvironmentVariable("Finance__WorkerEnabled", "false");
        Environment.SetEnvironmentVariable("Reminders__WorkerEnabled", "false");
        _ = Server;
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<FootballClub.Core.Modules.Privacy.IRemotePersonalData>(Remote);
            services.AddSingleton<RecordingEmailSender>();
            services.AddSingleton<FootballClub.BuildingBlocks.Web.IEmailSender>(sp => sp.GetRequiredService<RecordingEmailSender>());
            services.AddAuthentication(o => { o.DefaultAuthenticateScheme = TestAuthHandler.SchemeName; o.DefaultChallengeScheme = TestAuthHandler.SchemeName; })
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) && (d.ImplementationType?.Name.Contains("OutboxDispatcher") == true || d.ImplementationType?.Name.Contains("RabbitMqConsumer") == true)).ToList())
                services.Remove(d);
        });
    }

    /// <summary>Повертає клієнт, що діє від імені вказаного користувача.</summary>
    /// <param name="u">Користувач; <c>null</c> — анонімний.</param>
    public HttpClient As(TestUser? u)
    {
        var c = CreateClient();
        if (u is null) return c;
        c.DefaultRequestHeaders.Add("X-Test-User", u.Id.ToString());
        c.DefaultRequestHeaders.Add("X-Test-Roles", string.Join(',', u.Roles));
        c.DefaultRequestHeaders.Add("X-Test-Teams", string.Join(',', u.Teams));
        if (u.Mfa) c.DefaultRequestHeaders.Add("X-Test-Mfa", "1");
        return c;
    }

    /// <summary>Виконує SQL від імені власника та повертає значення першої колонки як рядки.</summary>
    /// <param name="sql">Запит.</param>
    public async Task<List<string>> QueryAsync(string sql)
    {
        await using var c = new NpgsqlConnection(OwnerConnection);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, c);
        await using var r = await cmd.ExecuteReaderAsync();
        var list = new List<string>();
        while (await r.ReadAsync()) list.Add(r.GetValue(0)?.ToString() ?? "");
        return list;
    }


    /// <inheritdoc />
    async Task IAsyncLifetime.DisposeAsync() { await base.DisposeAsync(); await _pg.DisposeAsync(); }
}

/// <summary>Допоміжні методи JSON для тестів API.</summary>
public static class Http
{
    /// <summary>Параметри JSON: camelCase, enum рядками.</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Читає тіло відповіді як <see cref="JsonElement"/>.</summary>
    /// <param name="r">Відповідь.</param>
    public static async Task<JsonElement> Body(this HttpResponseMessage r) =>
        JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    /// <summary>Надсилає JSON.</summary>
    /// <param name="c">Клієнт.</param>
    /// <param name="method">Метод.</param>
    /// <param name="url">Адреса.</param>
    /// <param name="body">Тіло.</param>
    public static Task<HttpResponseMessage> Send(this HttpClient c, HttpMethod method, string url, object? body = null) =>
        c.SendAsync(new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body, options: Json) });
}

/// <summary>Спільна колекція: один контейнер PostgreSQL і один екземпляр Core на всі інтеграційні тести.</summary>
[CollectionDefinition(Name)]
public sealed class CoreCollection : ICollectionFixture<CoreFactory>
{
    /// <summary>Назва колекції.</summary>
    public const string Name = "core";
}

/// <summary>Тестова відправка пошти: запам'ятовує листи; <see cref="Fail"/> імітує недоступний SMTP.</summary>
public sealed class RecordingEmailSender : FootballClub.BuildingBlocks.Web.IEmailSender
{
    private readonly object _gate = new();
    private readonly List<(string To, string Subject, string Body)> _sent = [];

    /// <summary>Чи кидати виняток при надсиланні.</summary>
    public volatile bool Fail;

    /// <summary>Знімок надісланих листів.</summary>
    public IReadOnlyList<(string To, string Subject, string Body)> Sent { get { lock (_gate) return _sent.ToList(); } }

    /// <inheritdoc />
    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        if (Fail) throw new InvalidOperationException("SMTP недоступний");
        lock (_gate) _sent.Add((to, subject, body));
        return Task.CompletedTask;
    }
}
