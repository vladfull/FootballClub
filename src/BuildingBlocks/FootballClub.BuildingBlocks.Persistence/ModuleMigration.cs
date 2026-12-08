using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace FootballClub.BuildingBlocks.Persistence;

/// <summary>Міграція бази одного модуля; застосовується обліковим записом-власником.</summary>
public interface IModuleMigrator
{
    /// <summary>Схема PostgreSQL модуля.</summary>
    string Schema { get; }

    /// <summary>Застосовує міграції модуля.</summary>
    /// <param name="ownerConnectionString">Рядок підключення власника.</param>
    /// <param name="ct">Токен скасування.</param>
    Task MigrateAsync(string ownerConnectionString, CancellationToken ct);
}

/// <summary>Міграції одного <see cref="DbContext"/>, що працює у власній схемі.</summary>
/// <typeparam name="TContext">Тип контексту модуля.</typeparam>
/// <param name="schema">Схема модуля.</param>
/// <param name="create">Фабрика контексту з параметрів.</param>
public sealed class ModuleMigrator<TContext>(string schema, Func<DbContextOptions<TContext>, TContext> create) : IModuleMigrator
    where TContext : DbContext
{
    /// <inheritdoc />
    public string Schema => schema;

    /// <inheritdoc />
    public async Task MigrateAsync(string ownerConnectionString, CancellationToken ct)
    {
        await using var ctx = create(ModuleDatabase.Options<TContext>(ownerConnectionString, schema));
        await ctx.Database.MigrateAsync(ct);
    }
}

/// <summary>Допоміжні методи підключення контексту модуля до БД.</summary>
public static class ModuleDatabase
{
    /// <summary>Параметри контексту: Npgsql, журнал міграцій у схемі модуля.</summary>
    /// <typeparam name="TContext">Тип контексту.</typeparam>
    /// <param name="connectionString">Рядок підключення.</param>
    /// <param name="schema">Схема модуля.</param>
    public static DbContextOptions<TContext> Options<TContext>(string connectionString, string schema) where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(connectionString, o => o.MigrationsHistoryTable("__ef_migrations_history", schema))
            .Options;

    /// <summary>Реєструє контекст модуля (від імені ролі модуля) та його мігратор.</summary>
    /// <typeparam name="TContext">Тип контексту.</typeparam>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="cfg">Конфігурація.</param>
    /// <param name="schema">Схема модуля.</param>
    /// <param name="create">Фабрика контексту з параметрів.</param>
    public static IServiceCollection AddModuleDatabase<TContext>(this IServiceCollection services, IConfiguration cfg, string schema,
        Func<DbContextOptions<TContext>, TContext> create) where TContext : DbContext
    {
        services.AddAuditing();
        services.AddDbContext<TContext>((sp, o) => o
            .UseNpgsql(CoreDatabase.RoleConnection(cfg, schema), n => n.MigrationsHistoryTable("__ef_migrations_history", schema))
            .AddInterceptors(sp.GetRequiredService<AuditSaveChangesInterceptor>()));
        services.AddSingleton<IModuleMigrator>(new ModuleMigrator<TContext>(schema, create));
        return services;
    }
}

/// <summary>Створення ролей БД, міграції всіх модулів і видача прав.</summary>
public static class CoreDatabaseMigrator
{
    /// <summary>Схеми, що мають власні ролі й гранти за замовчуванням (повний доступ до таблиць своєї схеми).</summary>
    private static readonly string[] AuditWriters =
        ["team", "training", "medical", "scouting", "contracts", "finance", "privacy", "notifications", "messaging"];

    /// <summary>Ключ advisory-блокування PostgreSQL, під яким виконуються міграції Core.</summary>
    private const long MigrationLockKey = 0x46434D49;

    /// <summary>Виконує повний цикл: ролі → міграції → гранти. Викликати від імені власника.</summary>
    /// <remarks>
    /// Екземпляри, що стартують одночасно, виконують цикл по черзі (advisory-блокування): без нього паралельні
    /// <c>ALTER ROLE</c> і <c>GRANT</c> завершуються помилкою «tuple concurrently updated».
    /// </remarks>
    /// <param name="migrators">Мігратори всіх модулів.</param>
    /// <param name="cfg">Конфігурація.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task RunAsync(IEnumerable<IModuleMigrator> migrators, IConfiguration cfg, CancellationToken ct = default)
    {
        var owner = CoreDatabase.OwnerConnection(cfg);
        var list = migrators.ToList();
        await using var conn = new NpgsqlConnection(owner);
        await conn.OpenAsync(ct);
        await Exec(conn, $"SELECT pg_advisory_lock({MigrationLockKey})", ct);
        try
        {
            await ApplyAsync(conn, owner, list, cfg, ct);
        }
        finally
        {
            await Exec(conn, $"SELECT pg_advisory_unlock({MigrationLockKey})", CancellationToken.None);
        }
    }

    private static async Task ApplyAsync(NpgsqlConnection conn, string owner, List<IModuleMigrator> list, IConfiguration cfg, CancellationToken ct)
    {
        foreach (var m in list) await EnsureRoleAsync(conn, CoreDatabase.RoleFor(m.Schema), CoreDatabase.RolePassword(cfg), ct);
        foreach (var m in list) await Exec(conn, $"CREATE SCHEMA IF NOT EXISTS \"{m.Schema}\"", ct);
        foreach (var m in list) await m.MigrateAsync(owner, ct);
        foreach (var m in list) await GrantAsync(conn, m.Schema, ct);
        foreach (var m in list) await RestrictAsync(conn, m.Schema, ct);
        if (list.Any(m => m.Schema == CoreDatabase.MessagingSchema))
            foreach (var m in list.Where(m => m.Schema != CoreDatabase.MessagingSchema && m.Schema != CoreDatabase.AuditSchema))
            {
                await Exec(conn, $"GRANT USAGE ON SCHEMA messaging TO \"{CoreDatabase.RoleFor(m.Schema)}\"", ct);
                await Exec(conn, $"GRANT INSERT ON messaging.outbox_messages TO \"{CoreDatabase.RoleFor(m.Schema)}\"", ct);
            }
        if (list.Any(m => m.Schema == CoreDatabase.AuditSchema)) await GrantAuditAsync(conn, list.Select(m => m.Schema), ct);
    }

    /// <summary>
    /// Таблиці «лише додавання»: роль модуля не має <c>DELETE</c>, а <c>UPDATE</c> — лише на перелічені колонки
    /// (для медичних записів — колонки анулювання <c>voided_*</c>).
    /// </summary>
    private static readonly (string Schema, string Table, string[] UpdatableColumns)[] AppendOnly =
    [
        ("medical", "medical_records", ["voided_at", "voided_by", "void_reason"]),
        ("contracts", "contract_documents", []),
    ];

    /// <summary>Таблиці, з яких роль модуля не може видаляти рядки (історія зберігається).</summary>
    private static readonly (string Schema, string Table)[] NoDelete =
    [
        ("medical", "medical_cases"),
        ("medical", "medical_cards"),
    ];

    private static async Task RestrictAsync(NpgsqlConnection c, string schema, CancellationToken ct)
    {
        var role = CoreDatabase.RoleFor(schema);
        foreach (var (s, t, cols) in AppendOnly.Where(a => a.Schema == schema))
        {
            await Exec(c, $"REVOKE UPDATE, DELETE ON \"{s}\".\"{t}\" FROM \"{role}\"", ct);
            if (cols.Length > 0)
                await Exec(c, $"GRANT UPDATE ({string.Join(", ", cols.Select(x => $"\"{x}\""))}) ON \"{s}\".\"{t}\" TO \"{role}\"", ct);
        }
        foreach (var (s, t) in NoDelete.Where(a => a.Schema == schema))
            await Exec(c, $"REVOKE DELETE ON \"{s}\".\"{t}\" FROM \"{role}\"", ct);
    }

    private static async Task Exec(NpgsqlConnection c, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, c);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task EnsureRoleAsync(NpgsqlConnection c, string role, string password, CancellationToken ct)
    {
        await using var q = new NpgsqlCommand(
            "SELECT format('CREATE ROLE %I LOGIN PASSWORD %L', @r::text, @p::text) WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = @r) " +
            "UNION ALL SELECT format('ALTER ROLE %I PASSWORD %L', @r::text, @p::text) WHERE EXISTS (SELECT 1 FROM pg_roles WHERE rolname = @r)", c);
        q.Parameters.AddWithValue("r", role);
        q.Parameters.AddWithValue("p", password);
        var sql = (string?)await q.ExecuteScalarAsync(ct);
        if (sql is not null) await Exec(c, sql, ct);
    }

    private static async Task GrantAsync(NpgsqlConnection c, string schema, CancellationToken ct)
    {
        var role = CoreDatabase.RoleFor(schema);
        await Exec(c, $"GRANT USAGE ON SCHEMA \"{schema}\" TO \"{role}\"", ct);
        if (schema == CoreDatabase.AuditSchema) return;
        await Exec(c, $"GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA \"{schema}\" TO \"{role}\"", ct);
        await Exec(c, $"GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA \"{schema}\" TO \"{role}\"", ct);
    }

    private static async Task GrantAuditAsync(NpgsqlConnection c, IEnumerable<string> schemas, CancellationToken ct)
    {
        foreach (var t in new[] { "change_log", "access_log" })
        {
            await Exec(c, $"REVOKE ALL ON audit.{t} FROM PUBLIC", ct);
            await Exec(c, $"REVOKE ALL ON audit.{t} FROM {string.Join(", ", schemas.Select(s => $"\"{CoreDatabase.RoleFor(s)}\""))}", ct);
            await Exec(c, $"GRANT SELECT, INSERT ON audit.{t} TO \"{CoreDatabase.RoleFor(CoreDatabase.AuditSchema)}\"", ct);
            foreach (var s in AuditWriters.Where(s => schemas.Contains(s)))
            {
                await Exec(c, $"GRANT USAGE ON SCHEMA audit TO \"{CoreDatabase.RoleFor(s)}\"", ct);
                await Exec(c, $"GRANT INSERT ON audit.{t} TO \"{CoreDatabase.RoleFor(s)}\"", ct);
            }
        }
    }
}
