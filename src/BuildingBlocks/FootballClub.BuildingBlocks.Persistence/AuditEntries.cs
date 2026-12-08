using Microsoft.EntityFrameworkCore;

namespace FootballClub.BuildingBlocks.Persistence;

/// <summary>Рядок журналу змін <c>audit.change_log</c>.</summary>
public sealed class AuditChangeLogEntry
{
    /// <summary>Ідентифікатор запису (UUID v7).</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Тип сутності.</summary>
    public string EntityType { get; set; } = "";
    /// <summary>Ідентифікатор сутності.</summary>
    public string EntityId { get; set; } = "";
    /// <summary>Дія: Created, Updated, Archived, StatusChanged, Anonymized.</summary>
    public string Action { get; set; } = "";
    /// <summary>Користувач, що виконав зміну; <c>null</c> для системних дій.</summary>
    public Guid? ChangedBy { get; set; }
    /// <summary>Момент зміни (UTC).</summary>
    public DateTimeOffset ChangedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>JSON-масив змін <c>[{field, old, new}]</c>.</summary>
    public string Changes { get; set; } = "[]";
    /// <summary>Причина зміни (за потреби).</summary>
    public string? Reason { get; set; }
    /// <summary>Ідентифікатор кореляції запиту.</summary>
    public string? CorrelationId { get; set; }
}

/// <summary>Рядок журналу доступу <c>audit.access_log</c>: читання медичних, контрактних і фінансових даних.</summary>
public sealed class AuditAccessLogEntry
{
    /// <summary>Ідентифікатор запису (UUID v7).</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Користувач, що читав дані.</summary>
    public Guid? UserId { get; set; }
    /// <summary>Тип ресурсу.</summary>
    public string ResourceType { get; set; } = "";
    /// <summary>Ідентифікатор ресурсу.</summary>
    public string? ResourceId { get; set; }
    /// <summary>Дія (Read, List тощо).</summary>
    public string Action { get; set; } = "Read";
    /// <summary>Момент доступу (UTC).</summary>
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>IP-адреса клієнта.</summary>
    public string? Ip { get; set; }
}

/// <summary>Відображення журналів аудиту на таблиці схеми <c>audit</c>.</summary>
public static class AuditModelExtensions
{
    /// <summary>Додає до моделі таблиці <c>audit.change_log</c> і <c>audit.access_log</c>.</summary>
    /// <param name="b">Побудовник моделі.</param>
    /// <param name="excludeFromMigrations">
    /// <c>true</c> для модулів-«писців»: таблиці створює лише міграція модуля Audit.
    /// </param>
    public static ModelBuilder ApplyAuditLogs(this ModelBuilder b, bool excludeFromMigrations)
    {
        b.Entity<AuditChangeLogEntry>(e =>
        {
            e.ToTable("change_log", CoreDatabase.AuditSchema, t => { if (excludeFromMigrations) t.ExcludeFromMigrations(); });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.EntityType).HasColumnName("entity_type").IsRequired();
            e.Property(x => x.EntityId).HasColumnName("entity_id").IsRequired();
            e.Property(x => x.Action).HasColumnName("action").IsRequired();
            e.Property(x => x.ChangedBy).HasColumnName("changed_by");
            e.Property(x => x.ChangedAt).HasColumnName("changed_at");
            e.Property(x => x.Changes).HasColumnName("changes").HasColumnType("jsonb");
            e.Property(x => x.Reason).HasColumnName("reason");
            e.Property(x => x.CorrelationId).HasColumnName("correlation_id");
            e.HasIndex(x => new { x.EntityType, x.EntityId, x.ChangedAt });
        });
        b.Entity<AuditAccessLogEntry>(e =>
        {
            e.ToTable("access_log", CoreDatabase.AuditSchema, t => { if (excludeFromMigrations) t.ExcludeFromMigrations(); });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.UserId).HasColumnName("user_id");
            e.Property(x => x.ResourceType).HasColumnName("resource_type").IsRequired();
            e.Property(x => x.ResourceId).HasColumnName("resource_id");
            e.Property(x => x.Action).HasColumnName("action").IsRequired();
            e.Property(x => x.At).HasColumnName("at");
            e.Property(x => x.Ip).HasColumnName("ip");
            e.HasIndex(x => new { x.ResourceType, x.At });
        });
        return b;
    }
}
