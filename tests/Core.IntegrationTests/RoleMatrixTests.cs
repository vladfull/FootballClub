using System.Net;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Матриця доступу «роль × ендпоїнт» для Team і Audit: одна перевірка на кожну комбінацію.</summary>
[Collection(CoreCollection.Name)]
public class RoleMatrixTests(CoreFactory f)
{
    private static readonly string[] AllRoles =
        ["Admin", "Coach", "Medical", "SportsScience", "Scout", "SportingDirector", "Legal", "HR", "TicketManager", "Marketing", "Finance", "Executive", "Player", "Fan"];

    private static HashSet<string> Set(params string[] roles) => [.. roles];

    /// <summary>Рядок матриці: метод, адреса, ролі з доступом.</summary>
    public static IEnumerable<object[]> Matrix()
    {
        (string Name, HttpMethod Method, string Url, object? Body, HashSet<string> Allowed)[] rows =
        [
            ("teams.read", HttpMethod.Get, "/api/v1/teams", null, [.. AllRoles.Where(r => r != "Fan")]),
            ("teams.create", HttpMethod.Post, "/api/v1/teams", new { name = "Matrix", category = "FirstTeam" }, Set("Admin")),
            ("staff.read", HttpMethod.Get, "/api/v1/staff", null, Set("Admin", "HR", "SportingDirector")),
            ("staff.create", HttpMethod.Post, "/api/v1/staff",
                new { firstName = "A", lastName = "B", position = "P", department = "Coaching", teamIds = Array.Empty<Guid>() }, Set("Admin", "HR")),
            ("matches.read", HttpMethod.Get, "/api/v1/matches", null, [.. AllRoles.Where(r => r != "Fan")]),
            ("matches.create", HttpMethod.Post, "/api/v1/matches",
                new { competition = "Ліга", opponent = "Матриця", kickoffAt = DateTimeOffset.UtcNow.AddDays(30), venue = "Home" }, Set("Admin", "Coach", "TicketManager")),
            ("audit.changes", HttpMethod.Get, "/api/v1/audit/changes", null, Set("Admin", "Coach", "Medical", "SportingDirector", "Legal", "TicketManager")),
            ("audit.access", HttpMethod.Get, "/api/v1/audit/access", null, Set("Admin")),
            ("notifications.read", HttpMethod.Get, "/api/v1/notifications", null, [.. AllRoles]),
        ];
        foreach (var r in rows)
            foreach (var role in AllRoles)
                yield return [r.Name, role, r.Method.Method, r.Url, r.Body is null ? "" : System.Text.Json.JsonSerializer.Serialize(r.Body, Http.Json), r.Allowed.Contains(role)];
    }

    /// <summary>Роль з доступом отримує 2xx, без доступу — 403 (а не 404/500).</summary>
    [Theory]
    [MemberData(nameof(Matrix))]
    public async Task Role_access_matrix(string name, string role, string method, string url, string body, bool allowed)
    {
        var req = new HttpRequestMessage(new HttpMethod(method), url);
        if (body.Length > 0) req.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        var r = await f.As(TestUser.With(role)).SendAsync(req);
        if (allowed) Assert.True((int)r.StatusCode is >= 200 and < 300, $"{name}/{role}: очікувався успіх, отримано {(int)r.StatusCode}");
        else Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    /// <summary>Журнал доступу вимагає MFA: Admin без <c>amr=mfa</c> отримує 403.</summary>
    [Fact]
    public async Task Admin_without_mfa_cannot_read_access_log()
    {
        var r = await f.As(TestUser.With("Admin").WithoutMfa()).GetAsync("/api/v1/audit/access");
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    private async Task<Guid> NewMatchAsync()
    {
        var r = await f.As(TestUser.With("Admin")).Send(HttpMethod.Post, "/api/v1/matches",
            new { competition = "Ліга", opponent = "Дії", kickoffAt = DateTimeOffset.UtcNow.AddDays(10), venue = "Home" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    /// <summary>Життєвий цикл матчу: перенесення/призупинення/скасування — Admin і TicketManager; результат — Admin і Coach.</summary>
    [Theory]
    [InlineData("Admin", "suspend", true)] [InlineData("TicketManager", "suspend", true)] [InlineData("Coach", "suspend", false)]
    [InlineData("Medical", "suspend", false)] [InlineData("Scout", "suspend", false)]
    [InlineData("Admin", "cancel", true)] [InlineData("TicketManager", "cancel", true)] [InlineData("Coach", "cancel", false)]
    [InlineData("Admin", "result", true)] [InlineData("Coach", "result", true)] [InlineData("TicketManager", "result", false)]
    [InlineData("Legal", "result", false)]
    public async Task Match_lifecycle_role_matrix(string role, string action, bool allowed)
    {
        var id = await NewMatchAsync();
        object body = action == "result" ? new { result = "1:0" } : new { reason = "тест" };
        var r = await f.As(TestUser.With(role)).Send(HttpMethod.Post, $"/api/v1/matches/{id}/{action}", body);
        if (allowed) Assert.True(r.IsSuccessStatusCode, $"{role}/{action}: {(int)r.StatusCode}");
        else Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }
}
