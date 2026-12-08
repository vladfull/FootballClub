using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Storage;
using FootballClub.Core.Modules.Contracts.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>Контекст EF Core модуля Contracts; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class ContractsDbContext(DbContextOptions<ContractsDbContext> options) : DbContext(options)
{
    /// <summary>Контракти.</summary>
    public DbSet<Contract> Contracts => Set<Contract>();
    /// <summary>Версії документів контрактів.</summary>
    public DbSet<ContractDocument> Documents => Set<ContractDocument>();

    /// <summary>Трансферні вікна.</summary>
    public DbSet<TransferWindow> Windows => Set<TransferWindow>();
    /// <summary>Трансфери.</summary>
    public DbSet<Transfer> Transfers => Set<Transfer>();
    /// <summary>Документи трансферів.</summary>
    public DbSet<TransferDocument> TransferDocuments => Set<TransferDocument>();
    /// <summary>Довідник обов'язкових документів.</summary>
    public DbSet<RequiredDocument> RequiredDocuments => Set<RequiredDocument>();

    private static void Xmin<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, uint>> version) where T : class =>
        e.Property(version).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(ContractsModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: true)
            .ApplyMessaging(CoreDatabase.MessagingSchema, inbox: false, excludeFromMigrations: true);
        b.Entity<Contract>(e =>
        {
            e.ToTable("contracts"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Ignore(x => x.DomainEvents); e.Ignore(x => x.Salary); Xmin(e, x => x.Version);
            e.Property(x => x.PartyType).HasConversion<string>(); e.Property(x => x.ContractType).HasConversion<string>(); e.Property(x => x.Status).HasConversion<string>();
            e.Property<string?>(nameof(Contract.SalaryText)).HasColumnName("salary").HasEncryptedConversion().IsRequired();
            e.Property(x => x.BonusTerms).HasEncryptedConversion();
            e.Property(x => x.Currency).HasMaxLength(3); e.Property(x => x.ReleaseClause).HasPrecision(14, 2);
            e.HasIndex(x => new { x.PartyType, x.PartyId }); e.HasIndex(x => x.EndDate);
        });
        b.Entity<ContractDocument>(e =>
        {
            e.ToTable("contract_documents"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.HasIndex(x => new { x.ContractId, x.Version }).IsUnique();
        });
        b.Entity<TransferWindow>(e => { e.ToTable("transfer_windows"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Name).HasMaxLength(100); });
        b.Entity<Transfer>(e =>
        {
            e.ToTable("transfers"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Ignore(x => x.DomainEvents); e.Ignore(x => x.IsTerminal); Xmin(e, x => x.Version);
            e.Property(x => x.Direction).HasConversion<string>(); e.Property(x => x.Kind).HasConversion<string>(); e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Fee).HasPrecision(14, 2); e.Property(x => x.CounterpartyClub).HasMaxLength(200);
            e.HasIndex(x => x.Status); e.HasIndex(x => x.WindowId);
            e.HasOne<TransferWindow>().WithMany().HasForeignKey(x => x.WindowId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<TransferDocument>(e =>
        {
            e.ToTable("transfer_documents"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.DocType).HasMaxLength(60);
            e.HasIndex(x => x.TransferId);
            e.HasOne<Transfer>().WithMany().HasForeignKey(x => x.TransferId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RequiredDocument>(e =>
        {
            e.ToTable("required_documents"); e.HasKey(x => new { x.Stage, x.DocType }); e.Property(x => x.Stage).HasConversion<string>(); e.Property(x => x.DocType).HasMaxLength(60);
            e.HasData(TransferFlow.Seed);
        });
        b.UseSnakeCaseColumns(typeof(AuditChangeLogEntry), typeof(AuditAccessLogEntry), typeof(OutboxMessage));
    }
}

/// <summary>Підключення модуля Contracts до DI хоста Core.</summary>
public static class ContractsModuleExtensions
{
    /// <summary>Підключає БД модуля (роль, міграції) і сховище об'єктів.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddContractsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddObjectStorage(configuration);
        services.AddScoped<FootballClub.Core.Modules.Notifications.Contracts.IReminderSource, ContractsReminderSource>();
        services.AddScoped<IContractAccrualSource, ContractAccrualSource>();
        services.AddScoped<FootballClub.Core.Modules.Privacy.Contracts.IPersonalDataContributor, ContractsPrivacyContributor>();
        services.AddScoped<FootballClub.Core.Modules.Privacy.Contracts.IRetentionSource, ContractsPrivacyContributor>();
        return services.AddModuleDatabase<ContractsDbContext>(configuration, ContractsModuleInfo.Schema, o => new ContractsDbContext(o));
    }
}
