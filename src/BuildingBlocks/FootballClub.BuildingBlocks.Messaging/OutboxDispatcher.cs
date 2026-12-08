using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>
/// Фоновий сервіс, що щосекунди вибирає необроблені записи outbox (<c>FOR UPDATE SKIP LOCKED</c>, пакети по 100)
/// і публікує їх у RabbitMQ. Після 10 невдалих спроб запис більше не вибирається, а метрика <c>outbox_failed</c> зростає.
/// </summary>
/// <typeparam name="TDbContext">Контекст бази, що містить таблицю outbox.</typeparam>
/// <param name="scopes">Фабрика scope для отримання контексту.</param>
/// <param name="publisher">Видавець подій.</param>
/// <param name="log">Журнал.</param>
public sealed class OutboxDispatcher<TDbContext>(
    IServiceScopeFactory scopes, IEventPublisher publisher, ILogger<OutboxDispatcher<TDbContext>> log) : BackgroundService
    where TDbContext : DbContext
{
    private const int BatchSize = 100;
    private const int MaxAttempts = 10;

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        try
        {
            do
            {
                try { await DispatchBatchAsync(stoppingToken); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.LogError(ex, "Помилка обробки outbox");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) { /* штатне завершення */ }
    }

    private async Task DispatchBatchAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var entity = db.Model.FindEntityType(typeof(OutboxMessage))!;
        var table = $"\"{entity.GetSchema()}\".\"{entity.GetTableName()}\"";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002, EF1003
        var batch = await db.Set<OutboxMessage>().FromSqlRaw(
            $"SELECT * FROM {table} WHERE processed_at IS NULL AND attempts < {MaxAttempts} " +
            $"ORDER BY occurred_at LIMIT {BatchSize} FOR UPDATE SKIP LOCKED").ToListAsync(ct);
#pragma warning restore EF1002, EF1003

        foreach (var m in batch)
        {
            try
            {
                using var doc = JsonDocument.Parse(m.Payload);
                var correlation = doc.RootElement.TryGetProperty("correlationId", out var c) && c.TryGetGuid(out var g) ? g : m.Id;
                await publisher.PublishAsync(m.Type, m.Payload, m.Id, correlation, ct);
                m.ProcessedAt = DateTimeOffset.UtcNow;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                m.Attempts++;
                m.LastError = ex.Message;
                if (m.Attempts >= MaxAttempts)
                {
                    MessagingMetrics.OutboxFailed.Add(1);
                    log.LogError(ex, "Повідомлення outbox {Id} ({Type}) вичерпало спроби", m.Id, m.Type);
                }
            }
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        MessagingMetrics.SetPending(await db.Set<OutboxMessage>()
            .CountAsync(x => x.ProcessedAt == null && x.Attempts < MaxAttempts, ct));
    }
}
