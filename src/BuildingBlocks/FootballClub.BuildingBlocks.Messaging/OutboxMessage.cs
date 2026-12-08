namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Запис таблиці <c>outbox_messages</c>: подія, збережена в одній транзакції зі зміною даних.</summary>
public sealed class OutboxMessage
{
    /// <summary>Ідентифікатор повідомлення (збігається з <c>eventId</c> події).</summary>
    public Guid Id { get; set; }

    /// <summary>Тип події, він же routing key (напр. <c>core.match.postponed</c>).</summary>
    public string Type { get; set; } = "";

    /// <summary>Тіло події у форматі JSON.</summary>
    public string Payload { get; set; } = "";

    /// <summary>Момент настання події (UTC).</summary>
    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>Момент успішної публікації; <c>null</c>, якщо ще не опубліковано.</summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    /// <summary>Кількість невдалих спроб публікації.</summary>
    public int Attempts { get; set; }

    /// <summary>Текст останньої помилки публікації.</summary>
    public string? LastError { get; set; }
}

/// <summary>Запис таблиці <c>inbox_messages</c>: підтвердження того, що повідомлення вже оброблене споживачем.</summary>
public sealed class InboxMessage
{
    /// <summary>Ідентифікатор повідомлення (<c>eventId</c>).</summary>
    public Guid MessageId { get; set; }

    /// <summary>Назва споживача, який обробив повідомлення.</summary>
    public string Consumer { get; set; } = "";

    /// <summary>Момент обробки (UTC).</summary>
    public DateTimeOffset ProcessedAt { get; set; }
}
