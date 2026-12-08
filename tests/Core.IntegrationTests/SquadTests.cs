using System.Net;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Заявка на матч і реакція на зміну допуску.</summary>
[Collection(CoreCollection.Name)]
public class SquadTests(CoreFactory f)
{
    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");

    private sealed record Ctx(Guid TeamId, Guid MatchId, TestUser Coach, TestUser Doctor);

    private async Task<Ctx> NewCtxAsync()
    {
        var team = (await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "S-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();
        var m = await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/matches",
            new { competition = "Ліга", opponent = "Заявка", kickoffAt = DateTimeOffset.UtcNow.AddDays(5), venue = "Home" })).Body();
        return new Ctx(team, m.GetProperty("id").GetGuid(), TestUser.With("Coach").InTeams(team), TestUser.With("Medical").InTeams(team));
    }

    private async Task<Guid> NewPlayerAsync(Guid team)
    {
        var pr = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Гравець", lastName = "Заявки" + Guid.NewGuid().ToString("N")[..5], firstNameEn = "Squad", lastNameEn = "Player", birthDate = "1999-09-09",
            nationalities = new[] { "UA" }, positions = new[] { "CM" }, teamId = team,
        });
        var p = await pr.Body();
        var id = p.GetProperty("id").GetGuid();
        await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{id}", new { version = p.GetProperty("version").GetUInt32(), status = "Active" });
        return id;
    }

    private Task<HttpResponseMessage> Put(Ctx c, params Guid[] players) =>
        f.As(c.Coach).Send(HttpMethod.Put, $"/api/v1/matches/{c.MatchId}/squad",
            new { players = players.Select((p, i) => new { playerId = p, role = i < 11 ? "Starter" : "Substitute" }) });

    private async Task Clear(Ctx c, Guid player, string status, string? restrictions = null)
    {
        var r = await f.As(c.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{player}/clearance", new { status, reasonPublic = "травма", restrictions });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }

    private async Task OpenCase(Ctx c, Guid player) =>
        Assert.Equal(HttpStatusCode.Created, (await f.As(c.Doctor).Send(HttpMethod.Post, "/api/v1/medical/cases",
            new { playerId = player, caseType = "Injury", severity = "Moderate", diagnosis = "d" })).StatusCode);

    /// <summary>Гравця з NotCleared / IndividualTraining додати не можна (422), інших — можна.</summary>
    [Fact]
    public async Task Cannot_add_not_cleared_or_individual_training_player()
    {
        var c = await NewCtxAsync();
        var ok = await NewPlayerAsync(c.TeamId); var nc = await NewPlayerAsync(c.TeamId); var it = await NewPlayerAsync(c.TeamId); var lim = await NewPlayerAsync(c.TeamId);
        await OpenCase(c, nc); await OpenCase(c, it);
        await Clear(c, nc, "NotCleared");
        await Clear(c, it, "NotCleared"); await Clear(c, it, "IndividualTraining");
        await Clear(c, lim, "LimitedClearance", "без контактних вправ");

        var bad = await Put(c, ok, nc, it);
        Assert.Equal((HttpStatusCode)422, bad.StatusCode);
        var body = await bad.Body();
        Assert.Equal("team.squad.player_not_cleared", body.GetProperty("code").GetString());
        var blocked = body.GetProperty("playerIds").EnumerateArray().Select(x => x.GetGuid()).ToHashSet();
        Assert.Equal(new HashSet<Guid> { nc, it }, blocked);

        var good = await Put(c, ok, lim);
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
        Assert.Equal(2, (await good.Body()).GetProperty("players").GetArrayLength());
    }

    /// <summary>Зміна допуску гравця, що вже в заявці, дає заявці NeedsReview; повторне збереження повертає Draft.</summary>
    [Fact]
    public async Task Clearance_change_marks_submitted_squad_needs_review()
    {
        var c = await NewCtxAsync();
        var a = await NewPlayerAsync(c.TeamId); var b = await NewPlayerAsync(c.TeamId);
        Assert.Equal(HttpStatusCode.OK, (await Put(c, a, b)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(c.Coach).Send(HttpMethod.Post, $"/api/v1/matches/{c.MatchId}/squad/submit")).StatusCode);
        Assert.Equal("Submitted", (await (await f.As(c.Coach).GetAsync($"/api/v1/matches/{c.MatchId}/squad")).Body()).GetProperty("status").GetString());

        await OpenCase(c, a);
        await Clear(c, a, "NotCleared");
        var sq = await (await f.As(c.Coach).GetAsync($"/api/v1/matches/{c.MatchId}/squad")).Body();
        Assert.Equal("NeedsReview", sq.GetProperty("status").GetString());
        Assert.True(sq.GetProperty("needsReview").GetBoolean());
        Assert.Contains(sq.GetProperty("players").EnumerateArray(), p => p.GetProperty("playerId").GetGuid() == a && p.GetProperty("clearance").GetString() == "NotCleared");

        var resubmit = await f.As(c.Coach).Send(HttpMethod.Post, $"/api/v1/matches/{c.MatchId}/squad/submit");
        Assert.Equal((HttpStatusCode)422, resubmit.StatusCode);
        Assert.Equal("Draft", (await (await Put(c, b)).Body()).GetProperty("status").GetString());
        Assert.Equal("Submitted", (await (await f.As(c.Coach).Send(HttpMethod.Post, $"/api/v1/matches/{c.MatchId}/squad/submit")).Body()).GetProperty("status").GetString());
    }

    /// <summary>Заявки інших матчів і гравців поза заявкою не позначаються; LimitedClearance не вимагає перегляду.</summary>
    [Fact]
    public async Task Only_squads_with_affected_player_in_future_matches_are_marked()
    {
        var c = await NewCtxAsync();
        var a = await NewPlayerAsync(c.TeamId); var b = await NewPlayerAsync(c.TeamId); var other = await NewPlayerAsync(c.TeamId);
        await Put(c, a, b);
        await OpenCase(c, other);
        await Clear(c, other, "NotCleared");
        Assert.Equal("Draft", (await (await f.As(c.Coach).GetAsync($"/api/v1/matches/{c.MatchId}/squad")).Body()).GetProperty("status").GetString());
        await Clear(c, a, "LimitedClearance", "обмежене навантаження");
        Assert.Equal("Draft", (await (await f.As(c.Coach).GetAsync($"/api/v1/matches/{c.MatchId}/squad")).Body()).GetProperty("status").GetString());
    }

    /// <summary>Ролі: змінює заявку лише Coach своєї команди; читають Admin, Coach, Medical, SportsScience, SportingDirector.</summary>
    [Fact]
    public async Task Squad_role_matrix_and_team_scope()
    {
        var c = await NewCtxAsync();
        var a = await NewPlayerAsync(c.TeamId);
        var body = new { players = new[] { new { playerId = a, role = "Starter" } } };
        foreach (var role in new[] { "Admin", "Medical", "SportsScience", "SportingDirector", "Scout", "Legal", "Fan" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With(role).InTeams(c.TeamId)).Send(HttpMethod.Put, $"/api/v1/matches/{c.MatchId}/squad", body)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With(role).InTeams(c.TeamId)).Send(HttpMethod.Post, $"/api/v1/matches/{c.MatchId}/squad/submit")).StatusCode);
        }
        foreach (var role in new[] { "Admin", "Coach", "Medical", "SportsScience", "SportingDirector" })
            Assert.Equal(HttpStatusCode.OK, (await f.As(TestUser.With(role).InTeams(c.TeamId)).GetAsync($"/api/v1/matches/{c.MatchId}/squad")).StatusCode);
        foreach (var role in new[] { "Scout", "Legal", "Finance", "Fan" })
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With(role)).GetAsync($"/api/v1/matches/{c.MatchId}/squad")).StatusCode);
        var stranger = await f.As(TestUser.With("Coach").InTeams(Guid.NewGuid())).Send(HttpMethod.Put, $"/api/v1/matches/{c.MatchId}/squad", body);
        Assert.Equal(HttpStatusCode.Forbidden, stranger.StatusCode);
        Assert.Equal("team.squad.player_out_of_scope", (await stranger.Body()).GetProperty("code").GetString());
    }

    /// <summary>Валідація заявки: дубль гравця, понад 11 в основі, зіграний матч, порожня подача.</summary>
    [Fact]
    public async Task Squad_validation_rules()
    {
        var c = await NewCtxAsync();
        var a = await NewPlayerAsync(c.TeamId);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(c, a, a)).StatusCode);
        var many = new List<Guid>(); for (var i = 0; i < 12; i++) many.Add(await NewPlayerAsync(c.TeamId));
        var tooMany = await f.As(c.Coach).Send(HttpMethod.Put, $"/api/v1/matches/{c.MatchId}/squad", new { players = many.Select(p => new { playerId = p, role = "Starter" }) });
        Assert.Equal("team.squad.too_many_players", (await tooMany.Body()).GetProperty("code").GetString());
        Assert.Equal((HttpStatusCode)422, (await f.As(c.Coach).Send(HttpMethod.Post, $"/api/v1/matches/{c.MatchId}/squad/submit")).StatusCode);
        await f.As(Admin).Send(HttpMethod.Post, $"/api/v1/matches/{c.MatchId}/result", new { result = "1:0" });
        var closed = await Put(c, a);
        Assert.Equal((HttpStatusCode)422, closed.StatusCode);
        Assert.Equal("team.squad.match_closed", (await closed.Body()).GetProperty("code").GetString());
    }
}
