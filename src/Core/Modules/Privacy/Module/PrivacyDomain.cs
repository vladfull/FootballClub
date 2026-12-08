using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.Modules.Privacy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Privacy;

/// <summary>Вид запиту суб'єкта даних.</summary>
public enum RequestKind
{
    /// <summary>Експорт усіх персональних даних суб'єкта в архів JSON.</summary>
    Export,
    /// <summary>Анонімізація персональних полів із збереженням агрегованої статистики.</summary>
    Anonymize
}

/// <summary>Стан запиту суб'єкта даних.</summary>
public enum RequestStatus
{
    /// <summary>Створено, ще не виконано.</summary>
    Pending,
    /// <summary>Експорт гравця чекає підтвердження медичної частини користувачем ролі Medical.</summary>
    AwaitingMedicalConfirmation,
    /// <summary>Виконано.</summary>
    Completed,
    /// <summary>Не вдалося виконати (причина в полі помилки; можна повторити новим запитом).</summary>
    Failed
}

/// <summary>Запит суб'єкта персональних даних на експорт або анонімізацію.</summary>
public sealed class DataSubjectRequest
{
    /// <summary>Ідентифікатор запиту.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Тип суб'єкта.</summary>
    public SubjectType SubjectType { get; set; }
    /// <summary>Ідентифікатор суб'єкта (гравець, працівник або обліковий запис вболівальника).</summary>
    public Guid SubjectId { get; set; }
    /// <summary>Вид запиту.</summary>
    public RequestKind Kind { get; set; }
    /// <summary>Стан.</summary>
    public RequestStatus Status { get; set; } = RequestStatus.Pending;
    /// <summary>Джерело: <c>Manual</c> (адміністратор) або <c>Retention</c> (щоденне завдання строків зберігання).</summary>
    public string Source { get; set; } = "Manual";
    /// <summary>Хто створив запит (<c>null</c> для системи).</summary>
    public Guid? RequestedBy { get; set; }
    /// <summary>Причина або підстава запиту.</summary>
    public string? Reason { get; set; }
    /// <summary>Створено.</summary>
    public DateTimeOffset RequestedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Виконано.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>Хто підтвердив медичну частину.</summary>
    public Guid? MedicalConfirmedBy { get; set; }
    /// <summary>Коли підтверджено медичну частину.</summary>
    public DateTimeOffset? MedicalConfirmedAt { get; set; }
    /// <summary>Ключ архіву в об'єктному сховищі (лише експорт).</summary>
    public string? ArchiveKey { get; set; }
    /// <summary>Підсумок без персональних даних (JSON: розділи й кількість змінених записів).</summary>
    public string? Summary { get; set; }
    /// <summary>Технічна причина помилки (без персональних даних).</summary>
    public string? Error { get; set; }
}

/// <summary>Контекст EF Core модуля Privacy; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class PrivacyDbContext(DbContextOptions<PrivacyDbContext> options) : DbContext(options)
{
    /// <summary>Запити суб'єктів даних.</summary>
    public DbSet<DataSubjectRequest> Requests => Set<DataSubjectRequest>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(PrivacyModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: true)
            .ApplyMessaging(CoreDatabase.MessagingSchema, inbox: false, excludeFromMigrations: true);
        b.Entity<DataSubjectRequest>(e =>
        {
            e.ToTable("data_subject_requests"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.SubjectType).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Source).HasMaxLength(20); e.Property(x => x.Summary).HasColumnType("jsonb");
            e.HasIndex(x => new { x.SubjectType, x.SubjectId, x.Kind }); e.HasIndex(x => x.Status);
        });
        b.UseSnakeCaseColumns(typeof(AuditChangeLogEntry), typeof(AuditAccessLogEntry), typeof(OutboxMessage));
    }
}
