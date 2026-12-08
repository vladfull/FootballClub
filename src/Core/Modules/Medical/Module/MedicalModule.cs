using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Medical.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FootballClub.Core.Modules.Medical;

/// <summary>Контекст EF Core модуля Medical; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class MedicalDbContext(DbContextOptions<MedicalDbContext> options) : DbContext(options)
{
    /// <summary>Медичні картки.</summary>
    public DbSet<MedicalCard> Cards => Set<MedicalCard>();
    /// <summary>Медичні випадки.</summary>
    public DbSet<MedicalCase> Cases => Set<MedicalCase>();
    /// <summary>Медичні записи (append-only).</summary>
    public DbSet<MedicalRecord> Records => Set<MedicalRecord>();
    /// <summary>Статуси допуску.</summary>
    public DbSet<ClearanceStatus> Clearances => Set<ClearanceStatus>();
    /// <summary>Заплановані огляди.</summary>
    public DbSet<ScheduledCheckup> Checkups => Set<ScheduledCheckup>();

    private static void Xmin<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, uint>> version) where T : class =>
        e.Property(version).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(MedicalModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: true)
            .ApplyMessaging(CoreDatabase.MessagingSchema, inbox: false, excludeFromMigrations: true);
        b.Entity<MedicalCard>(e =>
        {
            e.ToTable("medical_cards"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); Xmin(e, x => x.Version);
            e.HasIndex(x => x.PlayerId).IsUnique();
            e.Property(x => x.BloodType).HasEncryptedConversion();
            e.Property(x => x.Allergies).HasEncryptedConversion();
            e.Property(x => x.ChronicConditions).HasEncryptedConversion();
        });
        b.Entity<MedicalCase>(e =>
        {
            e.ToTable("medical_cases"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); Xmin(e, x => x.Version);
            e.Property(x => x.CaseType).HasConversion<string>();
            e.Property(x => x.Severity).HasConversion<string>();
            e.Property(x => x.Status).HasConversion<string>();
            e.Property<string?>(nameof(MedicalCase.Diagnosis)).HasEncryptedConversion().IsRequired();
            e.Property(x => x.Mechanism).HasEncryptedConversion();
            e.HasIndex(x => new { x.PlayerId, x.Status });
        });
        b.Entity<MedicalRecord>(e =>
        {
            e.ToTable("medical_records"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.RecordType).HasConversion<string>();
            e.Property<string?>(nameof(MedicalRecord.ClinicalNotes)).HasEncryptedConversion().IsRequired();
            e.HasIndex(x => new { x.PlayerId, x.RecordedAt });
            e.HasIndex(x => x.CaseId);
        });
        b.Entity<ClearanceStatus>(e =>
        {
            e.ToTable("clearance_statuses"); e.HasKey(x => x.PlayerId); e.Property(x => x.PlayerId).ValueGeneratedNever(); Xmin(e, x => x.Version);
            e.Property(x => x.Status).HasConversion<string>();
        });
        b.Entity<ScheduledCheckup>(e =>
        {
            e.ToTable("scheduled_checkups"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => x.DueAt);
            e.HasIndex(x => x.PlayerId);
        });
        b.UseSnakeCaseColumns(typeof(AuditChangeLogEntry), typeof(AuditAccessLogEntry), typeof(OutboxMessage));
    }
}

/// <summary>Підключення модуля Medical до DI хоста Core.</summary>
public static class MedicalModuleExtensions
{
    /// <summary>Підключає БД модуля (роль, міграції) і сервіси; канал реального часу за замовчуванням порожній.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddMedicalModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IStaffRealtime, NullStaffRealtime>();
        services.AddScoped<IClearanceLookup, ClearanceLookup>();
        services.AddScoped<FootballClub.Core.Modules.Privacy.Contracts.IPersonalDataContributor, MedicalPrivacyContributor>();
        return services.AddModuleDatabase<MedicalDbContext>(configuration, MedicalModuleInfo.Schema, o => new MedicalDbContext(o));
    }
}

/// <summary>Підключення ендпоїнтів модуля Medical.</summary>
public static class MedicalEndpointExtensions
{
    /// <summary>Підключає ендпоїнти медичних даних і допуску.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static Microsoft.AspNetCore.Routing.IEndpointRouteBuilder MapMedicalModuleEndpoints(this Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app) =>
        app.MapMedicalEndpoints().MapClearanceEndpoints();
}
