using FootballClub.BuildingBlocks.Messaging;
using FootballClub.IntegrationEvents;

namespace FootballClub.Analytics;

/// <summary>Обробник тестової події: зберігає факт отримання (разом із записом inbox — в одній транзакції).</summary>
/// <param name="db">Контекст бази analytics.</param>
public sealed class TestPingHandler(AnalyticsDb db) : IIntegrationEventHandler<TestPing>
{
    /// <inheritdoc />
    public Task HandleAsync(TestPing e, CancellationToken ct)
    {
        db.ReceivedPings.Add(new ReceivedPing { EventId = e.EventId, Message = e.Message, ReceivedAt = DateTimeOffset.UtcNow });
        return Task.CompletedTask;
    }
}
