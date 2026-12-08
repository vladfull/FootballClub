using System.Net;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Чутливі поля зберігаються в БД шифротекстом (AES-256-GCM з ідентифікатором ключа), у журналі змін маскуються.</summary>
[Collection(CoreCollection.Name)]
public class FieldEncryptionTests(CoreFactory f)
{
    private static FieldCipher Cipher(string active, params (string Id, byte Start)[] keys)
    {
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Encryption:ActiveKeyId"] = active }
            .Concat(keys.ToDictionary(k => $"Encryption:Keys:{k.Id}", k => (string?)Convert.ToBase64String(Enumerable.Range(k.Start, 32).Select(i => (byte)i).ToArray())))).Build();
        return new FieldCipher(cfg);
    }

    [Fact]
    public void Roundtrip_uses_random_nonce_and_embeds_key_id()
    {
        var c = Cipher("a", ("a", 1));
        var x = c.Encrypt("AA123456"); var y = c.Encrypt("AA123456");
        Assert.StartsWith("enc:v1:a:", x);
        Assert.NotEqual(x, y);
        Assert.DoesNotContain("AA123456", x);
        Assert.Equal("AA123456", c.Decrypt(x));
        Assert.Equal("legacy plain", c.Decrypt("legacy plain"));
    }

    [Fact]
    public void Tampered_ciphertext_is_rejected_and_rotation_keeps_old_values_readable()
    {
        var old = Cipher("a", ("a", 1));
        var v = old.Encrypt("secret");
        var rotated = Cipher("b", ("a", 1), ("b", 50));
        Assert.Equal("secret", rotated.Decrypt(v));
        Assert.False(rotated.UsesActiveKey(v));
        Assert.StartsWith("enc:v1:b:", rotated.Encrypt("secret"));
        var bad = v[..^2] + (v[^2] == 'A' ? "B=" : "A=");
        Assert.ThrowsAny<Exception>(() => rotated.Decrypt(bad));
        Assert.Throws<InvalidOperationException>(() => Cipher("zzz", ("a", 1)));
    }

    [Fact]
    public async Task Player_sensitive_fields_are_ciphertext_in_db_plain_in_api_and_masked_in_audit()
    {
        var admin = TestUser.With("Admin");
        var team = (await (await f.As(admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "Enc-" + Guid.NewGuid().ToString("N")[..5], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();
        var r = await f.As(TestUser.With("Legal")).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Шифр", lastName = "Тестовий" + Guid.NewGuid().ToString("N")[..4], firstNameEn = "Cipher", lastNameEn = "Test", birthDate = "2007-01-01",
            nationalities = new[] { "UA" }, positions = new[] { "CM" }, teamId = team, passportNo = "ZZ9988776", guardianContact = "+380501234567",
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Body()).GetProperty("id").GetGuid();

        var raw = await f.QueryAsync($"SELECT passport_no || '|' || guardian_contact FROM team.players WHERE id = '{id}'");
        Assert.StartsWith("enc:v1:t1:", raw[0]);
        Assert.DoesNotContain("ZZ9988776", raw[0]); Assert.DoesNotContain("+380501234567", raw[0]);

        var dto = await (await f.As(admin).GetAsync($"/api/v1/players/{id}")).Body();
        Assert.Equal("ZZ9988776", dto.GetProperty("passportNo").GetString());
        Assert.Equal("+380501234567", dto.GetProperty("guardianContact").GetString());

        var audit = await f.QueryAsync($"SELECT changes::text FROM audit.change_log WHERE entity_id = '{id}'");
        Assert.DoesNotContain("ZZ9988776", audit[0]);
        Assert.Contains("<encrypted>", audit[0]);
    }

    [Fact]
    public async Task Backfill_encrypts_legacy_plaintext_and_rotates_old_keys()
    {
        var team = await f.QueryAsync("SELECT id FROM team.teams LIMIT 1");
        var id = Guid.CreateVersion7();
        await f.QueryAsync($"INSERT INTO team.players (id, first_name, last_name, first_name_en, last_name_en, birth_date, nationalities, passport_no, positions, team_id, status, created_at, updated_at) " +
                           $"VALUES ('{id}','a','Legacy{id:N}','a','b','1990-01-01',ARRAY['UA'],'LEGACY-PASS',ARRAY[]::text[],'{(team.Count > 0 ? team[0] : Guid.NewGuid().ToString())}','Active',now(),now()) RETURNING id");
        var cfg = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:Core"] = f.OwnerConnection }).Build();
        var n = await FieldEncryption.BackfillAsync(cfg, [("team.players", "passport_no")]);
        Assert.True(n >= 1);
        var raw = (await f.QueryAsync($"SELECT passport_no FROM team.players WHERE id = '{id}'"))[0];
        Assert.StartsWith("enc:v1:t1:", raw);
        Assert.Equal("LEGACY-PASS", FieldEncryption.Current.Decrypt(raw));
        Assert.Equal(0, await FieldEncryption.BackfillAsync(cfg, [("team.players", "passport_no")]));
    }
}
