using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Одночасний старт кількох екземплярів Core на порожній базі.</summary>
[Collection(CoreCollection.Name)]
public class MigrationConcurrencyTests(CoreFactory factory)
{
    /// <summary>Паралельні запуски мігратора на новій базі завершуються без помилок.</summary>
    [Fact]
    public async Task Parallel_migration_of_empty_database_succeeds()
    {
        var name = "mig_" + Guid.NewGuid().ToString("N");
        await factory.QueryAsync($"CREATE DATABASE {name}");
        var cs = new NpgsqlConnectionStringBuilder(factory.OwnerConnection) { Database = name }.ConnectionString;
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Core"] = cs, ["Core:RolePassword"] = CoreDatabase.DevRolePassword }).Build();
        var migrators = factory.Services.GetServices<IModuleMigrator>().ToList();

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => CoreDatabaseMigrator.RunAsync(migrators, cfg))));
    }
}
