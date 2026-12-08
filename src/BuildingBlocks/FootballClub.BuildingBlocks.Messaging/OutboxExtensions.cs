using System.Text.Json;
using FootballClub.IntegrationEvents;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Параметри JSON-серіалізації інтеграційних подій.</summary>
public static class EventJson
{
    /// <summary>Налаштування: <c>camelCase</c>.</summary>
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}

/// <summary>Запис інтеграційних подій в outbox у транзакції зміни даних.</summary>
public static class OutboxExtensions
{
    /// <summary>
    /// Додає подію в outbox поточного контексту. Подія зберігається разом з наступним <c>SaveChanges</c>
    /// в одній транзакції зі зміною даних, а публікує її <see cref="OutboxDispatcher{TDbContext}"/>.
    /// </summary>
    /// <param name="db">Контекст, модель якого містить <see cref="OutboxMessage"/>.</param>
    /// <param name="e">Інтеграційна подія.</param>
    public static void AddOutboxEvent(this DbContext db, IntegrationEvent e) =>
        db.Set<OutboxMessage>().Add(new OutboxMessage
        {
            Id = e.EventId,
            Type = e.Type,
            Payload = JsonSerializer.Serialize(e, e.GetType(), EventJson.Options),
            OccurredAt = e.OccurredAt
        });
}
