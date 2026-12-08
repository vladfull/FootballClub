using Microsoft.Extensions.Configuration;
using Npgsql;

namespace FootballClub.BuildingBlocks.Persistence;

/// <summary>Правила доступу до бази <c>core</c>: рядки підключення власника та ролей модулів.</summary>
public static class CoreDatabase
{
    /// <summary>Пароль службових ролей за замовчуванням — лише для середовища Development.</summary>
    public const string DevRolePassword = "core-dev-password";

    /// <summary>Схема службових таблиць outbox, що належить сервісу Core.</summary>
    public const string MessagingSchema = "messaging";

    /// <summary>Схема журналів аудиту.</summary>
    public const string AuditSchema = "audit";

    /// <summary>Повертає ім'я ролі БД для схеми, напр. <c>core_team</c>.</summary>
    /// <param name="schema">Назва схеми модуля.</param>
    public static string RoleFor(string schema) => $"core_{schema}";

    /// <summary>Рядок підключення власника схем (застосовує міграції).</summary>
    /// <param name="cfg">Конфігурація (<c>ConnectionStrings:Core</c>).</param>
    public static string OwnerConnection(IConfiguration cfg) =>
        cfg.GetConnectionString("Core") ?? throw new InvalidOperationException("ConnectionStrings:Core is not configured");

    /// <summary>Пароль службових ролей: з <c>Core:RolePassword</c>, у Development — значення за замовчуванням.</summary>
    /// <param name="cfg">Конфігурація.</param>
    public static string RolePassword(IConfiguration cfg) =>
        cfg["Core:RolePassword"]
        ?? (string.Equals(cfg["ASPNETCORE_ENVIRONMENT"], "Development", StringComparison.OrdinalIgnoreCase)
            ? DevRolePassword
            : throw new InvalidOperationException("Core:RolePassword is not configured"));

    /// <summary>Рядок підключення від імені ролі модуля (права лише на свою схему).</summary>
    /// <param name="cfg">Конфігурація.</param>
    /// <param name="schema">Схема модуля.</param>
    public static string RoleConnection(IConfiguration cfg, string schema) =>
        new NpgsqlConnectionStringBuilder(OwnerConnection(cfg))
        {
            Username = RoleFor(schema),
            Password = RolePassword(cfg),
        }.ConnectionString;
}
