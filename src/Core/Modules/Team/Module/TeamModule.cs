using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Core.Modules.Team;

/// <summary>Контекст EF Core модуля Team; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class TeamDbContext(DbContextOptions<TeamDbContext> options) : DbContext(options)
{
    /// <summary>Команди.</summary>
    public DbSet<Team> Teams => Set<Team>();
    /// <summary>Гравці.</summary>
    public DbSet<Player> Players => Set<Player>();
    /// <summary>Працівники.</summary>
    public DbSet<StaffMember> Staff => Set<StaffMember>();
    /// <summary>Матчі.</summary>
    public DbSet<Match> Matches => Set<Match>();
    /// <summary>Заявки на матчі.</summary>
    public DbSet<MatchSquad> Squads => Set<MatchSquad>();
    /// <summary>Зовнішні ідентифікатори гравців.</summary>
    public DbSet<PlayerExternalId> ExternalIds => Set<PlayerExternalId>();

    private static void Common<T>(EntityTypeBuilder<T> e) where T : BuildingBlocks.Domain.Entity<Guid>
    {
        e.HasKey(x => x.Id);
        e.Property(x => x.Id).ValueGeneratedNever();
        e.Ignore(x => x.DomainEvents);
    }

    private static void Xmin<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, uint>> version) where T : class =>
        e.Property(version).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(TeamModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: true)
            .ApplyMessaging(CoreDatabase.MessagingSchema, inbox: false, excludeFromMigrations: true);
        b.Entity<Team>(e =>
        {
            Common(e); Xmin(e, x => x.Version); e.ToTable("teams");
            e.Property(x => x.Category).HasConversion<string>();
        });
        b.Entity<Player>(e =>
        {
            Common(e); Xmin(e, x => x.Version); e.ToTable("players");
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.PassportNo).HasEncryptedConversion();
            e.Property(x => x.GuardianContact).HasEncryptedConversion();
            e.HasIndex(x => x.TeamId);
            e.HasIndex(x => new { x.LastName, x.BirthDate });
        });
        b.Entity<StaffMember>(e => { Common(e); Xmin(e, x => x.Version); e.ToTable("staff_members"); });
        b.Entity<Match>(e =>
        {
            Common(e); Xmin(e, x => x.Version); e.ToTable("matches");
            e.Property(x => x.Venue).HasConversion<string>();
            e.Property(x => x.Status).HasConversion<string>();
            e.Property(x => x.Score).HasColumnName("result");
            e.HasIndex(x => x.KickoffAt);
        });
        b.Entity<MatchSquad>(e =>
        {
            Common(e); Xmin(e, x => x.Version); e.ToTable("match_squads");
            e.Property(x => x.Status).HasConversion<string>();
            e.HasIndex(x => x.MatchId).IsUnique();
            e.HasMany(x => x.Players).WithOne().HasForeignKey(x => x.SquadId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<MatchSquadPlayer>(e =>
        {
            e.ToTable("match_squad_players"); e.HasKey(x => new { x.SquadId, x.PlayerId });
            e.Property(x => x.Role).HasConversion<string>();
            e.HasIndex(x => x.PlayerId);
        });
        b.Entity<PlayerExternalId>(e =>
        {
            e.ToTable("player_external_ids"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Provider).HasMaxLength(40); e.Property(x => x.ExternalId).HasMaxLength(100);
            e.HasIndex(x => new { x.Provider, x.ExternalId }).IsUnique();
            e.HasIndex(x => new { x.PlayerId, x.Provider }).IsUnique();
        });
        b.UseSnakeCaseColumns(typeof(AuditChangeLogEntry), typeof(AuditAccessLogEntry), typeof(OutboxMessage));
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        Touch();
        return base.SaveChangesAsync(cancellationToken);
    }

    /// <inheritdoc />
    public override int SaveChanges()
    {
        Touch();
        return base.SaveChanges();
    }

    private void Touch()
    {
        foreach (var e in ChangeTracker.Entries<BuildingBlocks.Domain.Entity<Guid>>().Where(x => x.State == EntityState.Modified))
            e.Property(nameof(BuildingBlocks.Domain.Entity<Guid>.UpdatedAt)).CurrentValue = DateTimeOffset.UtcNow;
    }
}

/// <summary>Підключення модуля Team до DI хоста Core.</summary>
public static class TeamModuleExtensions
{
    /// <summary>Підключає БД модуля (роль, міграції) і сервіси доступу до гравців.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddTeamModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<IPlayerAccessService, PlayerAccessService>();
        services.AddScoped<FootballClub.Core.Modules.Privacy.Contracts.IPersonalDataContributor, TeamPrivacyContributor>();
        services.AddScoped<IPlayerDirectory, PlayerDirectory>();
        services.AddScoped<IPlayerRegistrar, PlayerRegistrar>();
        services.AddScoped<ISquadReviewService, SquadReviewService>();
        return services.AddModuleDatabase<TeamDbContext>(configuration, TeamModuleInfo.Schema, o => new TeamDbContext(o));
    }
}
