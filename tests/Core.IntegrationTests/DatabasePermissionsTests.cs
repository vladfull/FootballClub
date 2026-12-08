using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Npgsql;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Права ролей БД на схеми та незмінність журналів аудиту.</summary>
[Collection(CoreCollection.Name)]
public class DatabasePermissionsTests(CoreFactory factory)
{
    private NpgsqlConnection Open(string schema)
    {
        var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(factory.OwnerConnection)
        { Username = CoreDatabase.RoleFor(schema), Password = CoreDatabase.DevRolePassword }.ConnectionString);
        c.Open();
        return c;
    }

    private static int Run(NpgsqlConnection c, string sql)
    {
        using var cmd = new NpgsqlCommand(sql, c);
        return cmd.ExecuteNonQuery();
    }

    private const string Insert =
        "INSERT INTO audit.change_log(id, entity_type, entity_id, action, changed_at, changes) VALUES (gen_random_uuid(), 'T', '1', 'Created', now(), '[]')";

    /// <summary>Роль аудиту й роль прикладного модуля можуть додавати записи в журнал змін.</summary>
    [Theory]
    [InlineData("audit")]
    [InlineData("team")]
    public void Roles_can_insert_into_change_log(string schema)
    {
        using var c = Open(schema);
        Assert.Equal(1, Run(c, Insert));
    }

    /// <summary>UPDATE, DELETE і TRUNCATE журналів завершуються помилкою прав (SQLSTATE 42501) для всіх ролей.</summary>
    [Theory]
    [InlineData("audit", "UPDATE audit.change_log SET reason = 'x'")]
    [InlineData("audit", "DELETE FROM audit.change_log")]
    [InlineData("audit", "TRUNCATE audit.change_log")]
    [InlineData("audit", "UPDATE audit.access_log SET action = 'x'")]
    [InlineData("audit", "DELETE FROM audit.access_log")]
    [InlineData("audit", "TRUNCATE audit.access_log")]
    [InlineData("team", "UPDATE audit.change_log SET reason = 'x'")]
    [InlineData("team", "DELETE FROM audit.change_log")]
    [InlineData("team", "TRUNCATE audit.change_log")]
    public void Audit_logs_are_immutable(string schema, string sql)
    {
        using var c = Open(schema);
        Run(c, Insert);
        var ex = Assert.Throws<PostgresException>(() => Run(c, sql));
        Assert.Equal("42501", ex.SqlState);
    }

    /// <summary>Роль модуля не може читати журнал і чужі схеми.</summary>
    [Theory]
    [InlineData("team", "SELECT count(*) FROM audit.change_log")]
    [InlineData("team", "SELECT count(*) FROM messaging.outbox_messages")]
    [InlineData("audit", "SELECT count(*) FROM messaging.outbox_messages")]
    public void Module_role_cannot_read_foreign_schema(string schema, string sql)
    {
        using var c = Open(schema);
        var ex = Assert.Throws<PostgresException>(() => Run(c, sql));
        Assert.Equal("42501", ex.SqlState);
    }

    /// <summary>Роль аудиту читає журнали.</summary>
    [Fact]
    public void Audit_role_can_select_logs()
    {
        using var c = Open("audit");
        using var cmd = new NpgsqlCommand("SELECT count(*) FROM audit.access_log", c);
        Assert.NotNull(cmd.ExecuteScalar());
    }

    /// <summary>Роль medical не може видаляти й редагувати медичні записи (UPDATE лише на колонки анулювання) і видаляти випадки.</summary>
    [Theory]
    [InlineData("DELETE FROM medical.medical_records")]
    [InlineData("UPDATE medical.medical_records SET clinical_notes = 'x'")]
    [InlineData("UPDATE medical.medical_records SET recorded_at = now()")]
    [InlineData("TRUNCATE medical.medical_records")]
    [InlineData("DELETE FROM medical.medical_cases")]
    public void Medical_role_cannot_change_or_delete_records(string sql)
    {
        using var c = Open("medical");
        var ex = Assert.Throws<PostgresException>(() => Run(c, sql));
        Assert.Equal("42501", ex.SqlState);
    }

    /// <summary>Анулювання (колонки voided_*) дозволене ролі medical на рівні БД.</summary>
    [Fact]
    public void Medical_role_can_void_but_only_via_void_columns()
    {
        using var o = new NpgsqlConnection(factory.OwnerConnection); o.Open();
        var id = Guid.NewGuid();
        Run(o, $"INSERT INTO medical.medical_records(id, player_id, record_type, recorded_at, author_id, clinical_notes, attachment_keys) VALUES ('{id}', gen_random_uuid(), 'Note', now(), gen_random_uuid(), 'n', '{{}}')");
        using var c = Open("medical");
        Assert.Equal(1, Run(c, $"UPDATE medical.medical_records SET voided_at = now(), voided_by = gen_random_uuid(), void_reason = 'r' WHERE id = '{id}'"));
    }
}
