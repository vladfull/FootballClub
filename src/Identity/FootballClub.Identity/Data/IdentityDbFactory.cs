using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace FootballClub.Identity.Data;

/// <summary>Фабрика <see cref="IdentityDb"/> для <c>dotnet ef</c> (час проєктування).</summary>
public sealed class IdentityDbFactory : IDesignTimeDbContextFactory<IdentityDb>
{
    /// <summary>Створює контекст із локальним рядком підключення (без запуску застосунку).</summary>
    /// <param name="args">Аргументи командного рядка (не використовуються).</param>
    public IdentityDb CreateDbContext(string[] args)
    {
        var o = new DbContextOptionsBuilder<IdentityDb>()
            .UseNpgsql("Host=localhost;Database=identity;Username=postgres;Password=postgres");
        o.UseOpenIddict<Guid>();
        return new IdentityDb(o.Options);
    }
}
