using FootballClub.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Host;

/// <summary>Службовий контекст бази <c>core</c>: outbox і inbox сервісу Core.</summary>
/// <param name="options">Параметри контексту.</param>
public sealed class CoreDb(DbContextOptions<CoreDb> options) : DbContext(options)
{
    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyMessaging("messaging", inbox: true);
}

/// <summary>Маркер збірки Core.Host для архітектурних тестів.</summary>
public sealed class AssemblyMarker;
