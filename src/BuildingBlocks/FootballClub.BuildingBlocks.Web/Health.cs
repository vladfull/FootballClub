using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace FootballClub.BuildingBlocks.Web;

/// <summary>Стан завершення роботи екземпляра: під час «зливання» він не готовий приймати новий трафік.</summary>
public sealed class ShutdownState
{
    private volatile bool _draining;

    /// <summary>Чи почалося завершення роботи.</summary>
    public bool IsDraining => _draining;

    /// <summary>Позначає початок завершення роботи.</summary>
    public void BeginDrain() => _draining = true;
}

/// <summary>Перевірка готовності, що виконує переданий запит до залежності.</summary>
/// <param name="probe">Запит; виняток означає недоступність.</param>
public sealed class DependencyCheck(Func<CancellationToken, Task> probe) : IHealthCheck
{
    /// <inheritdoc />
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await probe(timeout.Token);
            return HealthCheckResult.Healthy();
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy(exception: ex);
        }
    }
}

/// <summary>Реєстрація перевірок залежностей за конфігурацією сервісу.</summary>
public static class DependencyChecks
{
    /// <summary>Тег перевірок, що входять до <c>/health/ready</c>.</summary>
    public const string Ready = "ready";

    /// <summary>
    /// Додає перевірки для кожного рядка з <c>ConnectionStrings</c>, для <c>Redis:ConnectionString</c> і <c>RabbitMq:Uri</c>, якщо їх задано,
    /// а також перевірку «екземпляр не завершує роботу».
    /// </summary>
    /// <param name="checks">Будівник перевірок.</param>
    /// <param name="configuration">Конфігурація сервісу (читається під час перевірки).</param>
    /// <param name="state">Стан завершення роботи.</param>
    /// <returns>Той самий будівник.</returns>
    public static IHealthChecksBuilder AddDependencyChecks(this IHealthChecksBuilder checks, IConfiguration configuration, ShutdownState state)
    {
        checks.AddCheck("shutdown", () => state.IsDraining ? HealthCheckResult.Unhealthy() : HealthCheckResult.Healthy(), [Ready]);
        foreach (var cs in configuration.GetSection("ConnectionStrings").GetChildren())
        {
            var name = cs.Key;
            checks.Add(new HealthCheckRegistration("postgres:" + name.ToLowerInvariant(),
                _ => new DependencyCheck(ct => PingPostgresAsync(configuration.GetConnectionString(name)!, ct)), null, [Ready]));
        }
        if (!string.IsNullOrWhiteSpace(configuration["Redis:ConnectionString"]))
            checks.Add(new HealthCheckRegistration("redis",
                _ => new DependencyCheck(ct => PingRedisAsync(configuration["Redis:ConnectionString"]!, ct)), null, [Ready]));
        if (!string.IsNullOrWhiteSpace(configuration["RabbitMq:Uri"]))
            checks.Add(new HealthCheckRegistration("rabbitmq",
                _ => new DependencyCheck(ct => ConnectAsync(new Uri(configuration["RabbitMq:Uri"]!), ct)), null, [Ready]));
        return checks;
    }

    private static async Task PingPostgresAsync(string connectionString, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT 1", connection);
        await command.ExecuteScalarAsync(ct);
    }

    private static async Task PingRedisAsync(string connectionString, CancellationToken ct)
    {
        var endpoint = connectionString.Split(',')[0].Split(':');
        using var client = new TcpClient();
        await client.ConnectAsync(endpoint[0], endpoint.Length > 1 ? int.Parse(endpoint[1], System.Globalization.CultureInfo.InvariantCulture) : 6379, ct);
        if (connectionString.Contains("password=", StringComparison.OrdinalIgnoreCase) || connectionString.Contains("ssl=true", StringComparison.OrdinalIgnoreCase)) return;
        var stream = client.GetStream();
        await stream.WriteAsync("PING\r\n"u8.ToArray(), ct);
        var buffer = new byte[16];
        var read = await stream.ReadAsync(buffer, ct);
        if (!Encoding.ASCII.GetString(buffer, 0, read).StartsWith("+PONG", StringComparison.Ordinal))
            throw new InvalidOperationException("Redis не відповів PONG");
    }

    private static async Task ConnectAsync(Uri uri, CancellationToken ct)
    {
        using var client = new TcpClient();
        await client.ConnectAsync(uri.Host, uri.Port > 0 ? uri.Port : uri.Scheme == "amqps" ? 5671 : 5672, ct);
    }
}
