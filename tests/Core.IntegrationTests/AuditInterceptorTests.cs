using System.Text.Json;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Сутність для перевірки аудиту.</summary>
[Audited]
public sealed class Sample
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public string Name { get; set; } = "";
    public string Status { get; set; } = "Active";
    [AuditMasked] public string? Secret { get; set; }
}

/// <summary>Контекст для перевірки аудиту (таблиця в схемі <c>team</c> створюється вручну).</summary>
public sealed class SampleDb(DbContextOptions<SampleDb> o) : DbContext(o)
{
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Sample>().ToTable("audit_samples", "team").HasKey(x => x.Id);
        b.ApplyAuditLogs(excludeFromMigrations: true);
    }
}

/// <summary>Користувач-заглушка.</summary>
public sealed class FakeUser(Guid id) : ICurrentUser
{
    public Guid? UserId => id;
    public string? CorrelationId => "corr-1";
    public string? Ip => "127.0.0.1";
    public string? Reason => "тест";
}

/// <summary>Перехоплювач пише в <c>audit.change_log</c> у тій самій транзакції; маскує чутливі поля.</summary>
[Collection(CoreCollection.Name)]
public class AuditInterceptorTests(CoreFactory factory)
{
    private static readonly Guid User = Guid.NewGuid();

    private async Task<SampleDb> OpenAsync()
    {
        await using (var c = new NpgsqlConnection(factory.OwnerConnection))
        {
            await c.OpenAsync();
            await using var cmd = new NpgsqlCommand(
                "CREATE TABLE IF NOT EXISTS team.audit_samples(\"Id\" uuid PRIMARY KEY, \"Name\" text, \"Status\" text, \"Secret\" text);" +
                "GRANT ALL ON team.audit_samples TO core_team;", c);
            await cmd.ExecuteNonQueryAsync();
        }
        var cs = new NpgsqlConnectionStringBuilder(factory.OwnerConnection)
        { Username = CoreDatabase.RoleFor("team"), Password = CoreDatabase.DevRolePassword }.ConnectionString;
        var opts = new DbContextOptionsBuilder<SampleDb>().UseNpgsql(cs).AddInterceptors(new AuditSaveChangesInterceptor(new FakeUser(User))).Options;
        return new SampleDb(opts);
    }

    private async Task<List<(string Action, string Changes, Guid? By, string? Reason)>> LogAsync(Guid id)
    {
        await using var c = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(factory.OwnerConnection).ConnectionString);
        await c.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT action, changes::text, changed_by, reason FROM audit.change_log WHERE entity_id = @id ORDER BY changed_at", c);
        cmd.Parameters.AddWithValue("id", id.ToString());
        var list = new List<(string, string, Guid?, string?)>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add((r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetGuid(2), r.IsDBNull(3) ? null : r.GetString(3)));
        return list;
    }

    /// <summary>Створення, зміна полів, зміна статусу й архівування дають відповідні дії; автор і причина записуються.</summary>
    [Fact]
    public async Task Changes_are_logged_with_actions_author_and_reason()
    {
        await using var db = await OpenAsync();
        var s = new Sample { Name = "A", Secret = "diagnosis" };
        db.Add(s);
        await db.SaveChangesAsync();
        s.Name = "B"; await db.SaveChangesAsync();
        s.Status = "Suspended"; await db.SaveChangesAsync();
        s.Status = "Archived"; await db.SaveChangesAsync();

        var log = await LogAsync(s.Id);
        Assert.Equal(["Created", "Updated", "StatusChanged", "Archived"], log.Select(x => x.Action));
        Assert.All(log, x => { Assert.Equal(User, x.By); Assert.Equal("тест", x.Reason); });
        using var updated = JsonDocument.Parse(log[1].Changes);
        var ch = updated.RootElement[0];
        Assert.Equal("name", ch.GetProperty("field").GetString());
        Assert.Equal("A", ch.GetProperty("old").GetString());
        Assert.Equal("B", ch.GetProperty("new").GetString());
    }

    /// <summary>Поля з <see cref="AuditMaskedAttribute"/> ніколи не потрапляють у журнал відкритим текстом.</summary>
    [Fact]
    public async Task Masked_fields_are_not_stored_in_plain_text()
    {
        await using var db = await OpenAsync();
        var s = new Sample { Name = "M", Secret = "very-secret-diagnosis" };
        db.Add(s); await db.SaveChangesAsync();
        s.Secret = "another-secret"; await db.SaveChangesAsync();
        var log = await LogAsync(s.Id);
        Assert.All(log, x => { Assert.DoesNotContain("-secret", x.Changes); Assert.Contains("<encrypted>", x.Changes); });
    }

    /// <summary>Запис у журнал і зміна даних — в одній транзакції: при помилці не лишається жодного з них.</summary>
    [Fact]
    public async Task Audit_row_is_atomic_with_data_change()
    {
        await using var db = await OpenAsync();
        var id = Guid.CreateVersion7();
        db.Add(new Sample { Id = id, Name = "X" });
        await db.SaveChangesAsync();
        await using var other = await OpenAsync();
        other.Add(new Sample { Id = id, Name = "duplicate-key" });
        await Assert.ThrowsAnyAsync<Exception>(() => other.SaveChangesAsync());
        Assert.Single(await LogAsync(id));
    }
}
