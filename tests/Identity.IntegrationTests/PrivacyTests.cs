using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using FootballClub.Identity.Data;
using Xunit;

namespace FootballClub.Identity.IntegrationTests;

/// <summary>Внутрішні API персональних даних облікових записів для Core (токен client credentials <c>core-svc</c>, scope <c>privacy.internal</c>).</summary>
[Collection(IdentityCollection.Name)]
public sealed class PrivacyTests(IdentityFactory f)
{
    private async Task<HttpClient> ServiceAsync(string client = "core-svc", string scope = "privacy.internal")
    {
        var c = f.CreateClient();
        var r = await c.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["grant_type"] = "client_credentials", ["client_id"] = client, ["client_secret"] = "dev-secret-change-me", ["scope"] = scope }));
        if (!r.IsSuccessStatusCode) return c;
        var token = (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("access_token").GetString();
        c.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return c;
    }

    private async Task<Guid> NewUserAsync()
    {
        var email = $"dsr{Guid.NewGuid():N}@test.local";
        return await f.WithDbAsync(async db =>
        {
            var u = new ApplicationUser { Id = Guid.NewGuid(), UserName = email, NormalizedUserName = email.ToUpperInvariant(), Email = email, NormalizedEmail = email.ToUpperInvariant(), PhoneNumber = "+380501112233", EmailConfirmed = true, SecurityStamp = Guid.NewGuid().ToString() };
            db.Users.Add(u);
            db.LoginAudits.Add(new LoginAudit { UserId = u.Id, LoginName = email, Success = true, Ip = "10.1.2.3", UserAgent = "test-agent" });
            await db.SaveChangesAsync();
            return u.Id;
        });
    }

    /// <summary>Експорт містить обліковий запис і журнал входів; анонімізація замінює пошту, телефон, логін, IP і деактивує запис.</summary>
    [Fact]
    public async Task Export_and_anonymize_work_for_service_client()
    {
        var id = await NewUserAsync();
        var svc = await ServiceAsync();
        var export = await svc.GetAsync($"/internal/v1/privacy/subjects/{id}/export");
        Assert.Equal(HttpStatusCode.OK, export.StatusCode);
        var body = await export.Content.ReadAsStringAsync();
        Assert.Contains("+380501112233", body);
        Assert.Contains("10.1.2.3", body);

        var an = await svc.PostAsJsonAsync($"/internal/v1/privacy/subjects/{id}/anonymize", new { pseudonym = "anon-abc123" });
        Assert.Equal(HttpStatusCode.OK, an.StatusCode);
        var after = await (await svc.GetAsync($"/internal/v1/privacy/subjects/{id}/export")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("+380501112233", after);
        Assert.DoesNotContain("10.1.2.3", after);
        Assert.DoesNotContain("test-agent", after);
        Assert.Contains("anon-abc123@anonymized.invalid", after);
        var u = await f.WithDbAsync(db => db.Users.AsNoTracking().FirstAsync(x => x.Id == id));
        Assert.False(u.IsActive);
        Assert.Null(u.PasswordHash);
        Assert.Equal(0, (await (await svc.PostAsJsonAsync($"/internal/v1/privacy/subjects/{id}/anonymize", new { pseudonym = "anon-abc123" })).Content.ReadFromJsonAsync<JsonElement>()).GetProperty("changed").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await svc.GetAsync($"/internal/v1/privacy/subjects/{Guid.NewGuid()}/export")).StatusCode);
        Assert.True(await f.WithDbAsync(db => db.ChangeLog.AnyAsync(l => l.EntityId == id.ToString() && l.Action == "Anonymized")));
    }

    /// <summary>Без токена, з токеном без scope та з токеном іншого клієнта доступу немає.</summary>
    [Fact]
    public async Task Internal_api_requires_privacy_scope()
    {
        var id = await NewUserAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.CreateClient().GetAsync($"/internal/v1/privacy/subjects/{id}/export")).StatusCode);
        var gates = await ServiceAsync("gates", "ticketing.entry");
        Assert.Contains((await gates.GetAsync($"/internal/v1/privacy/subjects/{id}/export")).StatusCode, new[] { HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized });
    }
}
