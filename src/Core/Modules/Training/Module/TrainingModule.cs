using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.Modules.Training.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using FootballClub.BuildingBlocks.Web;

namespace FootballClub.Core.Modules.Training;

/// <summary>Контекст EF Core модуля Training; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class TrainingDbContext(DbContextOptions<TrainingDbContext> options) : DbContext(options)
{
    /// <summary>Мікроцикли.</summary>
    public DbSet<Microcycle> Microcycles => Set<Microcycle>();
    /// <summary>Тренування.</summary>
    public DbSet<TrainingSession> Sessions => Set<TrainingSession>();
    /// <summary>Вправи.</summary>
    public DbSet<Exercise> Exercises => Set<Exercise>();
    /// <summary>Учасники тренувань.</summary>
    public DbSet<SessionParticipant> Participants => Set<SessionParticipant>();
    /// <summary>Показники навантаження.</summary>
    public DbSet<LoadMetric> LoadMetrics => Set<LoadMetric>();
    /// <summary>Пакети імпорту.</summary>
    public DbSet<ImportBatch> ImportBatches => Set<ImportBatch>();
    /// <summary>Прапорці ACWR.</summary>
    public DbSet<LoadFlag> LoadFlags => Set<LoadFlag>();
    /// <summary>Налаштування.</summary>
    public DbSet<TrainingSetting> Settings => Set<TrainingSetting>();

    private static void Xmin<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, uint>> version) where T : class =>
        e.Property(version).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(TrainingModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: true);
        b.Entity<Microcycle>(e =>
        {
            e.ToTable("microcycles"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Ignore(x => x.DomainEvents); Xmin(e, x => x.Version);
            e.HasIndex(x => new { x.TeamId, x.StartDate });
        });
        b.Entity<TrainingSession>(e =>
        {
            e.ToTable("sessions"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Ignore(x => x.DomainEvents); Xmin(e, x => x.Version);
            e.Property(x => x.Status).HasConversion<string>();
            e.HasIndex(x => new { x.TeamId, x.StartsAt });
            e.HasIndex(x => x.MicrocycleId);
            e.HasMany(x => x.Exercises).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Participants).WithOne().HasForeignKey(x => x.SessionId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<Exercise>(e => { e.ToTable("exercises"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Order).HasColumnName("sort_order"); });
        b.Entity<SessionParticipant>(e =>
        {
            e.ToTable("session_participants"); e.HasKey(x => new { x.SessionId, x.PlayerId });
            e.Property(x => x.Participation).HasConversion<string>();
            e.HasIndex(x => x.PlayerId);
        });
        b.Entity<LoadMetric>(e =>
        {
            e.ToTable("load_metrics"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Source).HasConversion<string>();
            e.Property(x => x.PlayerLoad).HasPrecision(12, 2); e.Property(x => x.Rpe).HasPrecision(4, 1); e.Property(x => x.SessionLoad).HasPrecision(12, 2);
            e.HasIndex(x => new { x.PlayerId, x.Date, x.SessionType, x.Source }).IsUnique();
            e.HasIndex(x => x.SessionId);
        });
        b.Entity<ImportBatch>(e =>
        {
            e.ToTable("import_batches"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Source).HasConversion<string>();
            e.Property(x => x.Errors).HasColumnType("jsonb");
            e.HasIndex(x => x.ImportedAt);
        });
        b.Entity<LoadFlag>(e =>
        {
            e.ToTable("load_flags"); e.HasKey(x => new { x.PlayerId, x.Date });
            e.Property(x => x.Flag).HasConversion<string>();
            e.Property(x => x.AcuteLoad).HasPrecision(12, 2); e.Property(x => x.ChronicLoad).HasPrecision(12, 2); e.Property(x => x.Acwr).HasPrecision(8, 3);
            e.HasIndex(x => x.Date);
        });
        b.Entity<TrainingSetting>(e => { e.ToTable("settings"); e.HasKey(x => x.Key); Xmin(e, x => x.Version); });
        b.UseSnakeCaseColumns(typeof(AuditChangeLogEntry), typeof(AuditAccessLogEntry));
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        foreach (var e in ChangeTracker.Entries<BuildingBlocks.Domain.Entity<Guid>>().Where(x => x.State == EntityState.Modified))
            e.Property(nameof(BuildingBlocks.Domain.Entity<Guid>.UpdatedAt)).CurrentValue = DateTimeOffset.UtcNow;
        return base.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Підключення модуля Training до DI хоста Core.</summary>
public static class TrainingModuleExtensions
{
    /// <summary>Підключає БД модуля (роль, міграції).</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddTrainingModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<IStaffRealtime, NullStaffRealtime>();
        services.TryAddSingleton<ITrackingProvider, FakeTrackingProvider>();
        services.AddScoped<FootballClub.Core.Modules.Privacy.Contracts.IPersonalDataContributor, TrainingPrivacyContributor>();
        return services.AddModuleDatabase<TrainingDbContext>(configuration, TrainingModuleInfo.Schema, o => new TrainingDbContext(o));
    }
}
