using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Обробник інтеграційної події певного типу. Обробка має бути ідемпотентною.</summary>
/// <typeparam name="TEvent">Тип події.</typeparam>
public interface IIntegrationEventHandler<in TEvent>
{
    /// <summary>Обробляє подію в межах транзакції inbox.</summary>
    /// <param name="e">Подія.</param>
    /// <param name="ct">Токен скасування.</param>
    Task HandleAsync(TEvent e, CancellationToken ct);
}

/// <summary>Реєстрація зв'язку «routing key → тип події → тип обробника».</summary>
/// <param name="RoutingKey">Тип події.</param>
/// <param name="EventType">CLR-тип події.</param>
/// <param name="HandlerType">CLR-тип обробника.</param>
public sealed record EventHandlerRegistration(string RoutingKey, Type EventType, Type HandlerType);

/// <summary>Реєстр обробників подій споживача.</summary>
public sealed class EventHandlerRegistry
{
    private readonly Dictionary<string, EventHandlerRegistration> _items = new();

    /// <summary>Усі зареєстровані обробники.</summary>
    public IReadOnlyCollection<EventHandlerRegistration> Items => _items.Values;

    /// <summary>Реєструє обробник для події.</summary>
    /// <typeparam name="TEvent">Тип події.</typeparam>
    /// <typeparam name="THandler">Тип обробника.</typeparam>
    /// <param name="routingKey">Тип події (routing key).</param>
    public EventHandlerRegistry Add<TEvent, THandler>(string routingKey) where THandler : IIntegrationEventHandler<TEvent>
    {
        _items[routingKey] = new EventHandlerRegistration(routingKey, typeof(TEvent), typeof(THandler));
        return this;
    }

    /// <summary>Шукає обробник за routing key.</summary>
    /// <param name="routingKey">Тип події.</param>
    /// <param name="registration">Знайдена реєстрація.</param>
    public bool TryGet(string routingKey, out EventHandlerRegistration registration) =>
        _items.TryGetValue(routingKey, out registration!);
}

/// <summary>Налаштування споживача: назва та черга.</summary>
/// <param name="Consumer">Назва споживача (ключ у таблиці inbox).</param>
/// <param name="Queue">Назва черги; поруч створюється <c>{Queue}.dlq</c>.</param>
public sealed record EventConsumerOptions(string Consumer, string Queue);

/// <summary>
/// Споживач подій RabbitMQ: власна черга з dead-letter-чергою, ідемпотентна обробка через inbox
/// (транзакція: запис у inbox + обробник), перепідключення після розриву.
/// </summary>
/// <typeparam name="TDbContext">Контекст бази з таблицею inbox.</typeparam>
public sealed class RabbitMqConsumer<TDbContext>(
    IServiceScopeFactory scopes, MessagingOptions options, EventConsumerOptions consumer,
    EventHandlerRegistry registry, ILogger<RabbitMqConsumer<TDbContext>> log) : BackgroundService
    where TDbContext : DbContext
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try { await RunAsync(stoppingToken); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Споживач {Consumer}: помилка підключення, повтор через 5 с", consumer.Consumer);
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); } catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var factory = new ConnectionFactory { Uri = new Uri(options.Uri) };
        await using var conn = await factory.CreateConnectionAsync(ct);
        await using var ch = await conn.CreateChannelAsync(cancellationToken: ct);
        var lost = new TaskCompletionSource();
        conn.ConnectionShutdownAsync += (_, _) => { lost.TrySetResult(); return Task.CompletedTask; };

        var dlq = consumer.Queue + ".dlq";
        await ch.ExchangeDeclareAsync(MessagingOptions.Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await ch.ExchangeDeclareAsync(MessagingOptions.DeadLetterExchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        await ch.QueueDeclareAsync(dlq, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
        await ch.QueueBindAsync(dlq, MessagingOptions.DeadLetterExchange, dlq, cancellationToken: ct);
        await ch.QueueDeclareAsync(consumer.Queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-dead-letter-exchange"] = MessagingOptions.DeadLetterExchange,
                ["x-dead-letter-routing-key"] = dlq
            }, cancellationToken: ct);
        foreach (var r in registry.Items)
            await ch.QueueBindAsync(consumer.Queue, MessagingOptions.Exchange, r.RoutingKey, cancellationToken: ct);
        await ch.BasicQosAsync(0, 10, false, ct);

        var rx = new AsyncEventingBasicConsumer(ch);
        rx.ReceivedAsync += async (_, ea) =>
        {
            try
            {
                await HandleAsync(ea, ct);
                await ch.BasicAckAsync(ea.DeliveryTag, false, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogError(ex, "Споживач {Consumer}: помилка обробки {Key}, повідомлення йде в DLQ", consumer.Consumer, ea.RoutingKey);
                await ch.BasicNackAsync(ea.DeliveryTag, false, requeue: false, ct);
            }
        };
        await ch.BasicConsumeAsync(consumer.Queue, autoAck: false, consumer: rx, cancellationToken: ct);

        await Task.WhenAny(lost.Task, Task.Delay(Timeout.Infinite, ct));
        ct.ThrowIfCancellationRequested();
        throw new InvalidOperationException("З'єднання з RabbitMQ втрачено");
    }

    private async Task HandleAsync(BasicDeliverEventArgs ea, CancellationToken ct)
    {
        if (!registry.TryGet(ea.RoutingKey, out var reg)) return;
        var messageId = Guid.Parse(ea.BasicProperties.MessageId!);
        var evt = JsonSerializer.Deserialize(ea.Body.Span, reg.EventType, EventJson.Options)!;

        using var activity = MessagingTracing.Source.StartActivity($"consume {ea.RoutingKey}", ActivityKind.Consumer,
            MessagingTracing.Extract(ea.BasicProperties.Headers));
        activity?.SetTag("messaging.system", "rabbitmq").SetTag("messaging.message.id", messageId)
            .SetTag("correlation_id", ea.BasicProperties.CorrelationId);
        using var logScope = log.BeginScope(new Dictionary<string, object?> { ["correlationId"] = ea.BasicProperties.CorrelationId });

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDbContext>();
        var entity = db.Model.FindEntityType(typeof(InboxMessage))!;
        var table = $"\"{entity.GetSchema()}\".\"{entity.GetTableName()}\"";

        await using var tx = await db.Database.BeginTransactionAsync(ct);
#pragma warning disable EF1002, EF1003
        var inserted = await db.Database.ExecuteSqlRawAsync(
            $"INSERT INTO {table} (message_id, consumer, processed_at) VALUES ({{0}}, {{1}}, {{2}}) ON CONFLICT DO NOTHING",
            [messageId, consumer.Consumer, DateTimeOffset.UtcNow], ct);
#pragma warning restore EF1002, EF1003
        if (inserted == 0) return;

        var handler = scope.ServiceProvider.GetRequiredService(reg.HandlerType);
        var task = (Task)reg.HandlerType.GetMethod("HandleAsync", [reg.EventType, typeof(CancellationToken)])!.Invoke(handler, [evt, ct])!;
        await task;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }
}
