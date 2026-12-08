using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.Modules.Scouting.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Core.Modules.Scouting;

/// <summary>Контекст EF Core модуля Scouting; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class ScoutingDbContext(DbContextOptions<ScoutingDbContext> options) : DbContext(options)
{
    /// <summary>Кандидати.</summary>
    public DbSet<Candidate> Candidates => Set<Candidate>();
    /// <summary>Скаутські звіти.</summary>
    public DbSet<ScoutReport> Reports => Set<ScoutReport>();
    /// <summary>Критерії оцінювання.</summary>
    public DbSet<RatingCriterion> Criteria => Set<RatingCriterion>();
    /// <summary>Шорт-листи.</summary>
    public DbSet<Shortlist> Shortlists => Set<Shortlist>();
    /// <summary>Кандидати в шорт-листах.</summary>
    public DbSet<ShortlistItem> ShortlistItems => Set<ShortlistItem>();

    private static void Xmin<T>(EntityTypeBuilder<T> e, System.Linq.Expressions.Expression<Func<T, uint>> version) where T : class =>
        e.Property(version).HasColumnName("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(ScoutingModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: true);
        b.Entity<Candidate>(e =>
        {
            e.ToTable("candidates"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Ignore(x => x.DomainEvents); Xmin(e, x => x.Version);
            e.Property(x => x.MarketValueEstimate).HasPrecision(14, 2);
            e.HasIndex(x => new { x.LastName, x.BirthDate });
        });
        b.Entity<ScoutReport>(e =>
        {
            e.ToTable("scout_reports"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Ignore(x => x.DomainEvents); e.Ignore(x => x.Ratings); Xmin(e, x => x.Version);
            e.Property(x => x.Recommendation).HasConversion<string>();
            e.Property(x => x.RatingsJson).HasColumnName("ratings").HasColumnType("jsonb");
            e.HasIndex(x => x.ClientGeneratedId).IsUnique();
            e.HasIndex(x => x.CandidateId);
        });
        b.Entity<RatingCriterion>(e =>
        {
            e.ToTable("rating_criteria"); e.HasKey(x => x.Key);
            e.HasData(Seed.Criteria);
        });
        b.Entity<Shortlist>(e =>
        {
            e.ToTable("shortlists"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Ignore(x => x.DomainEvents); Xmin(e, x => x.Version);
            e.HasMany(x => x.Items).WithOne().HasForeignKey(x => x.ShortlistId).OnDelete(DeleteBehavior.Cascade);
        });
        b.Entity<ShortlistItem>(e => { e.ToTable("shortlist_items"); e.HasKey(x => new { x.ShortlistId, x.CandidateId }); e.HasIndex(x => x.CandidateId); });
        b.UseSnakeCaseColumns(typeof(AuditChangeLogEntry), typeof(AuditAccessLogEntry));
    }
}

/// <summary>Довідкові дані: критерії оцінювання скаутів (uk/en), загальні й за групами позицій.</summary>
internal static class Seed
{
    private static RatingCriterion C(string key, string uk, string en, string? group = null) => new() { Key = key, NameUk = uk, NameEn = en, PositionGroup = group, Active = true };

    /// <summary>Початковий перелік критеріїв.</summary>
    public static readonly RatingCriterion[] Criteria =
    [
        C("technique", "Техніка", "Technique"), C("passing", "Передачі", "Passing"), C("vision", "Бачення поля", "Vision"),
        C("decision_making", "Прийняття рішень", "Decision making"), C("pace", "Швидкість", "Pace"), C("physical", "Фізичні дані", "Physical"),
        C("mentality", "Менталітет", "Mentality"),
        C("reflexes", "Реакція", "Reflexes", "GK"), C("handling", "Робота з м'ячем руками", "Handling", "GK"), C("distribution", "Розіграш від воріт", "Distribution", "GK"),
        C("tackling", "Відбір м'яча", "Tackling", "DEF"), C("marking", "Опіка", "Marking", "DEF"), C("aerial", "Гра головою", "Aerial ability", "DEF"),
        C("ball_control", "Контроль м'яча", "Ball control", "MID"), C("stamina", "Витривалість", "Stamina", "MID"),
        C("finishing", "Завершення атак", "Finishing", "FWD"), C("movement", "Рух без м'яча", "Off-the-ball movement", "FWD"),
    ];
}

/// <summary>Підключення модуля Scouting до DI хоста Core.</summary>
public static class ScoutingModuleExtensions
{
    /// <summary>Підключає БД модуля (роль, міграції) і реальний каталог кандидатів для Team.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddScoutingModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddScoped<ICandidateDirectory, CandidateDirectory>();
        return services.AddModuleDatabase<ScoutingDbContext>(configuration, ScoutingModuleInfo.Schema, o => new ScoutingDbContext(o));
    }
}

/// <summary>Реалізація <see cref="ICandidateDirectory"/> поверх таблиць Scouting.</summary>
/// <param name="db">Контекст модуля.</param>
internal sealed class CandidateDirectory(ScoutingDbContext db) : ICandidateDirectory
{
    /// <inheritdoc />
    public async Task<CandidateSnapshot?> GetAsync(Guid candidateId, CancellationToken ct)
    {
        var c = await db.Candidates.AsNoTracking().FirstOrDefaultAsync(x => x.Id == candidateId, ct);
        return c is null ? null : new CandidateSnapshot(c.Id, c.FirstName, c.LastName, c.BirthDate, c.Nationalities, c.Positions, c.ConvertedPlayerId);
    }

    /// <inheritdoc />
    public async Task<Guid?> FindDuplicateAsync(string lastName, DateOnly birthDate, IReadOnlyCollection<string> nationalities, CancellationToken ct)
    {
        var same = await db.Candidates.AsNoTracking().Where(c => c.BirthDate == birthDate && c.LastName.ToLower() == lastName.ToLower() && c.ConvertedPlayerId == null).ToListAsync(ct);
        return same.FirstOrDefault(c => c.Nationalities.Intersect(nationalities, StringComparer.OrdinalIgnoreCase).Any())?.Id;
    }

    /// <inheritdoc />
    public async Task MarkConvertedAsync(Guid candidateId, Guid playerId, CancellationToken ct)
    {
        var c = await db.Candidates.FirstOrDefaultAsync(x => x.Id == candidateId, ct);
        if (c is null) return;
        c.ConvertedPlayerId = playerId;
        await db.SaveChangesAsync(ct);
    }
}
