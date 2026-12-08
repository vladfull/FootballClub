using Microsoft.EntityFrameworkCore;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Налаштування моделі EF Core для таблиць outbox та inbox.</summary>
public static class MessagingModelBuilderExtensions
{
    /// <summary>Додає до моделі таблиці <c>outbox_messages</c> та <c>inbox_messages</c> у вказаній схемі.</summary>
    /// <param name="b">Побудовник моделі контексту.</param>
    /// <param name="schema">Схема PostgreSQL для службових таблиць.</param>
    /// <param name="inbox">Чи потрібна таблиця inbox (для сервісів-споживачів).</param>
    /// <param name="excludeFromMigrations"><c>true</c> для модулів-«писців»: таблицю створює лише міграція власника outbox.</param>
    public static ModelBuilder ApplyMessaging(this ModelBuilder b, string schema = "messaging", bool inbox = false, bool excludeFromMigrations = false)
    {
        b.Entity<OutboxMessage>(e =>
        {
            e.ToTable("outbox_messages", schema, t => { if (excludeFromMigrations) t.ExcludeFromMigrations(); });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.Type).HasColumnName("type");
            e.Property(x => x.Payload).HasColumnName("payload").HasColumnType("jsonb");
            e.Property(x => x.OccurredAt).HasColumnName("occurred_at");
            e.Property(x => x.ProcessedAt).HasColumnName("processed_at");
            e.Property(x => x.Attempts).HasColumnName("attempts");
            e.Property(x => x.LastError).HasColumnName("last_error");
            e.HasIndex(x => x.OccurredAt).HasFilter("processed_at IS NULL");
        });

        if (inbox)
        {
            b.Entity<InboxMessage>(e =>
            {
                e.ToTable("inbox_messages", schema);
                e.HasKey(x => new { x.MessageId, x.Consumer });
                e.Property(x => x.MessageId).HasColumnName("message_id").ValueGeneratedNever();
                e.Property(x => x.Consumer).HasColumnName("consumer");
                e.Property(x => x.ProcessedAt).HasColumnName("processed_at");
            });
        }
        return b;
    }
}
