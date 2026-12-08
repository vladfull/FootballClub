using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FootballClub.Identity.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FootballClub.Identity.IntegrationTests;

/// <summary>Вхід через OIDC, адміністрування користувачів, ролей і команд, журнали.</summary>
[Collection(IdentityCollection.Name)]
public sealed class AdminApiTests(IdentityFactory f) : IAsyncLifetime
{
    private static readonly Guid FirstTeam = Guid.Parse("0196b0a0-0000-7000-8000-000000000001");
    private static readonly Guid U19 = Guid.Parse("0196b0a0-0000-7000-8000-000000000002");
    private static bool _totpReady;
    private HttpClient _admin = null!;

    public async Task InitializeAsync()
    {
        if (!_totpReady) { await f.EnableTotpAsync("admin@demo.local"); _totpReady = true; }
        _admin = f.Api((await f.LoginAsync("admin@demo.local"))!.Access);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static string Email() => $"user{Guid.NewGuid():N}@test.local";

    private async Task<JsonElement> CreateUserAsync(string email, string[]? roles = null, Guid[]? teams = null)
    {
        var r = await _admin.PostAsJsonAsync("/api/v1/admin/users", new { email, password = "Strong-password-123", roles, teamIds = teams });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await r.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Admin_token_has_mfa_and_roles()
    {
        var t = await f.LoginAsync("admin@demo.local");
        Assert.Contains("mfa", t!.Claims.GetProperty("amr").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("Admin", t.Claims.GetProperty("role").GetString());
    }

    [Fact]
    public async Task Admin_without_totp_gets_no_token()
    {
        var email = Email();
        await CreateUserAsync(email, [FootballClub.BuildingBlocks.Web.Roles.Admin]);
        Assert.Null(await f.LoginAsync(email, "Strong-password-123"));
    }

    [Fact]
    public async Task Admin_api_requires_authentication_and_admin_role_with_mfa()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.CreateClient().GetAsync("/api/v1/admin/users")).StatusCode);
        var coach = f.Api((await f.LoginAsync("coach@demo.local"))!.Access);
        Assert.Equal(HttpStatusCode.Forbidden, (await coach.GetAsync("/api/v1/admin/users")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await coach.PostAsJsonAsync("/api/v1/admin/users", new { email = "x@y.z", password = "Strong-password-123" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _admin.GetAsync("/api/v1/admin/users")).StatusCode);
    }

    [Fact]
    public async Task Created_user_without_roles_has_no_role_claims()
    {
        var email = Email();
        var u = await CreateUserAsync(email);
        Assert.Empty(u.GetProperty("roles").EnumerateArray());
        var t = await f.LoginAsync(email, "Strong-password-123");
        Assert.NotNull(t);
        Assert.False(t.Claims.TryGetProperty("role", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Api(t.Access).GetAsync("/api/v1/admin/users")).StatusCode);
    }

    [Fact]
    public async Task Create_validates_input_and_rejects_duplicate()
    {
        var email = Email();
        await CreateUserAsync(email);
        var dup = await _admin.PostAsJsonAsync("/api/v1/admin/users", new { email, password = "Strong-password-123" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal("identity.email_taken", (await dup.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var weak = await _admin.PostAsJsonAsync("/api/v1/admin/users", new { email = Email(), password = "short" });
        Assert.Equal("identity.password_invalid", (await weak.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var role = await _admin.PostAsJsonAsync("/api/v1/admin/users", new { email = Email(), password = "Strong-password-123", roles = new[] { "Wizard" } });
        Assert.Equal("identity.role_unknown", (await role.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Roles_and_teams_changes_are_logged_and_reach_new_token_via_refresh()
    {
        var email = Email();
        var u = await CreateUserAsync(email, [FootballClub.BuildingBlocks.Web.Roles.Coach], [FirstTeam]);
        var id = u.GetProperty("id").GetGuid();
        var t = (await f.LoginAsync(email, "Strong-password-123"))!;
        Assert.Equal(FirstTeam.ToString(), t.Claims.GetProperty("team").GetString());

        var r = await _admin.PutAsJsonAsync($"/api/v1/admin/users/{id}/teams", new { teamIds = new[] { U19 }, reason = "переведення" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        r = await _admin.PutAsJsonAsync($"/api/v1/admin/users/{id}/roles", new { roles = new[] { "Scout" }, reason = "нова посада" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        Assert.Null(await f.RefreshAsync(t.Refresh!));
        var t2 = (await f.LoginAsync(email, "Strong-password-123"))!;
        Assert.Equal("Scout", t2.Claims.GetProperty("role").GetString());
        Assert.Equal(U19.ToString(), t2.Claims.GetProperty("team").GetString());

        var log = await _admin.GetFromJsonAsync<JsonElement>($"/api/v1/admin/identity-changes?userId={id}");
        var actions = log.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("action").GetString()).ToList();
        Assert.Contains("Created", actions); Assert.Contains("RolesChanged", actions); Assert.Contains("TeamsChanged", actions);
        var rolesEntry = log.GetProperty("items").EnumerateArray().First(x => x.GetProperty("action").GetString() == "RolesChanged");
        Assert.Equal("нова посада", rolesEntry.GetProperty("reason").GetString());
        Assert.Equal("Coach", rolesEntry.GetProperty("changes")[0].GetProperty("old").GetString());
        Assert.Equal("Scout", rolesEntry.GetProperty("changes")[0].GetProperty("new").GetString());
        Assert.NotEqual(Guid.Empty, rolesEntry.GetProperty("changedBy").GetGuid());
    }

    [Fact]
    public async Task Deactivated_user_cannot_login_or_refresh_and_can_be_reactivated()
    {
        var email = Email();
        var id = (await CreateUserAsync(email, [FootballClub.BuildingBlocks.Web.Roles.Scout])).GetProperty("id").GetGuid();
        var t = (await f.LoginAsync(email, "Strong-password-123"))!;
        var dr = await _admin.PostAsJsonAsync($"/api/v1/admin/users/{id}/deactivate", new { reason = "звільнення" }); Assert.True(dr.IsSuccessStatusCode, await dr.Content.ReadAsStringAsync());
        Assert.Null(await f.LoginAsync(email, "Strong-password-123"));
        Assert.Null(await f.RefreshAsync(t.Refresh!));
        Assert.Equal(HttpStatusCode.OK, (await _admin.PostAsJsonAsync($"/api/v1/admin/users/{id}/activate", new { })).StatusCode);
        Assert.NotNull(await f.LoginAsync(email, "Strong-password-123"));
    }

    [Fact]
    public async Task Cannot_deactivate_self_or_demote_last_admin()
    {
        var me = (await _admin.GetFromJsonAsync<JsonElement>("/api/v1/admin/users?q=admin@demo.local")).GetProperty("items")[0].GetProperty("id").GetGuid();
        var self = await _admin.PostAsJsonAsync($"/api/v1/admin/users/{me}/deactivate", new { });
        Assert.Equal(HttpStatusCode.Conflict, self.StatusCode);
        Assert.Equal("identity.self_deactivate", (await self.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var demote = await _admin.PutAsJsonAsync($"/api/v1/admin/users/{me}/roles", new { roles = new[] { "Coach" } });
        Assert.Equal("identity.last_admin", (await demote.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_and_are_visible_in_login_audit()
    {
        var email = Email();
        await CreateUserAsync(email, [FootballClub.BuildingBlocks.Web.Roles.Scout]);
        for (var i = 0; i < 5; i++) Assert.Null(await f.LoginAsync(email, "wrong-password-xx"));
        Assert.Null(await f.LoginAsync(email, "Strong-password-123"));

        var audit = await _admin.GetFromJsonAsync<JsonElement>($"/api/v1/admin/login-audit?login={Uri.EscapeDataString(email)}&success=false");
        var reasons = audit.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("reason").GetString()).ToList();
        Assert.Contains("locked_out", reasons);
        Assert.Contains("bad_password", reasons);

        var id = (await _admin.GetFromJsonAsync<JsonElement>($"/api/v1/admin/users?q={Uri.EscapeDataString(email)}")).GetProperty("items")[0];
        Assert.NotEqual(JsonValueKind.Null, id.GetProperty("lockedUntil").ValueKind);
        var un = await _admin.PostAsJsonAsync($"/api/v1/admin/users/{id.GetProperty("id").GetGuid()}/unlock", new { reason = "перевірено особу" });
        Assert.Equal(HttpStatusCode.OK, un.StatusCode);
        Assert.NotNull(await f.LoginAsync(email, "Strong-password-123"));
    }

    [Fact]
    public async Task Demo_seed_assigns_teams_to_scoped_roles()
    {
        var coach = (await f.LoginAsync("coach@demo.local"))!;
        Assert.Equal(FirstTeam.ToString(), coach.Claims.GetProperty("team").GetString());
        var u19 = (await f.LoginAsync("coach.u19@demo.local"))!;
        Assert.Equal(U19.ToString(), u19.Claims.GetProperty("team").GetString());
    }

    [Fact]
    public async Task List_filters_by_role_and_paginates()
    {
        var r = await _admin.GetFromJsonAsync<JsonElement>("/api/v1/admin/users?role=Coach&pageSize=1");
        Assert.Equal(1, r.GetProperty("pageSize").GetInt32());
        Assert.True(r.GetProperty("total").GetInt32() >= 2);
        Assert.All(r.GetProperty("items").EnumerateArray(), x => Assert.Contains("Coach", x.GetProperty("roles").EnumerateArray().Select(y => y.GetString())));
    }

    [Fact]
    public async Task Identity_change_log_cannot_be_modified_through_api()
    {
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await _admin.DeleteAsync("/api/v1/admin/identity-changes")).StatusCode);
        Assert.True(await f.WithDbAsync(db => db.ChangeLog.AnyAsync()));
    }

    [Fact]
    public async Task Logout_redirects_to_client_and_ends_identity_session()
    {
        var t = (await f.LoginAsync("coach@demo.local"))!;
        var http = t.Session!;
        const string authorize = "/connect/authorize?client_id=staff-web&redirect_uri=http%3A%2F%2Flocalhost%3A5173%2Fcallback&response_type=code&state=x&scope=openid" +
                                 "&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256";
        Assert.Contains("code=", (await http.GetAsync(authorize)).Headers.Location!.ToString());

        var r = await http.GetAsync($"/connect/logout?id_token_hint={t.IdToken}&post_logout_redirect_uri={Uri.EscapeDataString("http://localhost:5173")}");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.StartsWith("http://localhost:5173", r.Headers.Location!.ToString());

        Assert.Contains("/Account/Login", (await http.GetAsync(authorize)).Headers.Location!.ToString());
    }
}
