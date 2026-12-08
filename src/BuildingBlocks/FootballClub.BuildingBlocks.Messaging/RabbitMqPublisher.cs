using System.Diagnostics;
using System.Text;
using RabbitMQ.Client;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Публікує серіалізовані події в RabbitMQ.</summary>
public interface IEventPublisher
{
    /// <summary>Публікує повідомлення в обмін <c>fc.events</c> і чекає підтвердження брокера.</summary>
    /// <param name="routingKey">Тип події.</param>
    /// <param name="payloadJson">Тіло події (JSON).</param>
    /// <param name="messageId">Ідентифікатор повідомлення.</param>
    /// <param name="correlationId">Ідентифікатор кореляції.</param>
    /// <param name="ct">Токен скасування.</param>
    Task PublishAsync(string routingKey, string payloadJson, Guid messageId, Guid correlationId, CancellationToken ct);
}

/// <summary>Видавець на основі <c>RabbitMQ.Client</c> з publisher confirms.</summary>
/// <param name="options">Параметри підключення.</param>
public sealed class RabbitMqPublisher(MessagingOptions options) : IEventPublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;

    private async Task<IChannel> GetChannelAsync(CancellationToken ct)
    {
        if (_channel is { IsOpen: true }) return _channel;
        await _gate.WaitAsync(ct);
        try
        {
            if (_channel is { IsOpen: true }) return _channel;
            if (_connection is not null) await _connection.DisposeAsync();
            var factory = new ConnectionFactory { Uri = new Uri(options.Uri) };
            _connection = await factory.CreateConnectionAsync(ct);
            _channel = await _connection.CreateChannelAsync(
                new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
                ct);
            await _channel.ExchangeDeclareAsync(MessagingOptions.Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
            return _channel;
        }
        finally { _gate.Release(); }
    }

    /// <inheritdoc />
    public async Task PublishAsync(string routingKey, string payloadJson, Guid messageId, Guid correlationId, CancellationToken ct)
    {
        var channel = await GetChannelAsync(ct);
        using var activity = MessagingTracing.Source.StartActivity($"publish {routingKey}", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "rabbitmq").SetTag("messaging.message.id", messageId).SetTag("correlation_id", correlationId);
        var props = new BasicProperties
        {
            MessageId = messageId.ToString(),
            CorrelationId = correlationId.ToString(),
            ContentType = "application/json",
            Type = routingKey,
            DeliveryMode = DeliveryModes.Persistent,
            Headers = MessagingTracing.Inject(activity)
        };
        await channel.BasicPublishAsync(MessagingOptions.Exchange, routingKey, mandatory: false,
            basicProperties: props, body: Encoding.UTF8.GetBytes(payloadJson), cancellationToken: ct);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
        if (_connection is not null) await _connection.DisposeAsync();
        _gate.Dispose();
    }
}
