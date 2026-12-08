using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.Modules.Audit.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Core.Modules.Audit;

/// <summary>Контекст EF Core модуля Audit; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class AuditDbContext(DbContextOptions<AuditDbContext> options) : DbContext(options)
{
    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.HasDefaultSchema(AuditModuleInfo.Schema).ApplyAuditLogs(excludeFromMigrations: false);
}

/// <summary>Підключення модуля Audit до DI хоста Core.</summary>
public static class AuditModuleExtensions
{
    /// <summary>Реєструє сервіси модуля Audit. Підключає БД модуля (роль, міграції).</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddAuditModule(this IServiceCollection services, IConfiguration configuration) =>
        services.AddModuleDatabase<AuditDbContext>(configuration, AuditModuleInfo.Schema, o => new AuditDbContext(o));
}
