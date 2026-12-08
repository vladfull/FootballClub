using System.Net;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Кандидати, скаутські звіти (ідемпотентна синхронізація), шорт-листи, порівняння.</summary>
[Collection(CoreCollection.Name)]
public class ScoutingApiTests(CoreFactory f)
{
    private static readonly TestUser Director = TestUser.With("SportingDirector");
    private static readonly string[] AllRoles =
        ["Admin", "Coach", "Medical", "SportsScience", "Scout", "SportingDirector", "Legal", "HR", "TicketManager", "Marketing", "Finance", "Executive", "Player", "Fan"];

    private async Task<Guid> NewCandidateAsync(TestUser by, string? last = null, string nat = "UA")
    {
        var r = await f.As(by).Send(HttpMethod.Post, "/api/v1/candidates", new
        {
            firstName = "Кандидат", lastName = last ?? "Скаутський" + Guid.NewGuid().ToString("N")[..6], birthDate = "2004-04-04", nationalities = new[] { nat },
            positions = new[] { "ST" }, currentClub = "Клуб", marketValueEstimate = 500000,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    private object Report(Guid clientId, Guid candidate, int overall = 7, int potential = 8, Dictionary<string, int>? ratings = null) => new
    {
        clientGeneratedId = clientId, candidateId = candidate, matchObserved = "Динамо — Шахтар", observedAt = DateTimeOffset.UtcNow.AddDays(-1),
        ratings = ratings ?? new Dictionary<string, int> { ["technique"] = 7, ["pace"] = 8 }, overallRating = overall, potentialRating = potential,
        recommendation = "Monitor", comment = "Цікавий", videoLinks = new[] { "https://example.com/v1" }, createdOffline = true,
    };

    /// <summary>Матриця 2.2: читають Coach, SportsScience, Scout, SportingDirector, Legal; пишуть Scout і SportingDirector; решта — 403.</summary>
    [Fact]
    public async Task Role_matrix_for_candidates_and_reports()
    {
        var cid = await NewCandidateAsync(Director);
        string[] read = ["Coach", "SportsScience", "Scout", "SportingDirector", "Legal"], write = ["Scout", "SportingDirector"];
        foreach (var role in AllRoles)
        {
            var u = TestUser.With(role);
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync("/api/v1/candidates")).StatusCode);
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync($"/api/v1/scout-reports?candidateId={cid}")).StatusCode);
            var w = await f.As(u).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(Guid.NewGuid(), cid));
            Assert.Equal(write.Contains(role) ? HttpStatusCode.Created : HttpStatusCode.Forbidden, w.StatusCode);
            string[] sl = ["Coach", "Scout", "SportingDirector", "Legal"];
            Assert.Equal(sl.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync("/api/v1/shortlists")).StatusCode);
            var cs = await f.As(u).Send(HttpMethod.Post, "/api/v1/shortlists", new { title = "T", position = "ST", season = "2026/27" });
            Assert.Equal(role == "SportingDirector" ? HttpStatusCode.Created : HttpStatusCode.Forbidden, cs.StatusCode);
        }
    }

    /// <summary>Повторна синхронізація із тим самим clientGeneratedId → 200 з наявним звітом, дубліката немає; паралельні запити теж.</summary>
    [Fact]
    public async Task Same_client_generated_id_does_not_create_duplicate()
    {
        var scout = TestUser.With("Scout");
        var cid = await NewCandidateAsync(scout);
        var clientId = Guid.NewGuid();
        var first = await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(clientId, cid));
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var id = (await first.Body()).GetProperty("id").GetGuid();
        var again = await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(clientId, cid, overall: 3));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var body = await again.Body();
        Assert.Equal(id, body.GetProperty("id").GetGuid());
        Assert.Equal(7, body.GetProperty("overallRating").GetInt32());

        var parallelId = Guid.NewGuid();
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(parallelId, cid))));
        Assert.All(results, r => Assert.True(r.StatusCode is HttpStatusCode.Created or HttpStatusCode.OK));
        Assert.Equal("1", (await f.QueryAsync($"SELECT count(*) FROM scouting.scout_reports WHERE client_generated_id = '{parallelId}'"))[0]);
        Assert.Equal("2", (await f.QueryAsync($"SELECT count(*) FROM scouting.scout_reports WHERE candidate_id = '{cid}'"))[0]);
    }

    /// <summary>Валідація звіту: оцінки 1–10, відомі критерії, відео лише http(s); скаут змінює лише власні звіти, директор — будь-які.</summary>
    [Fact]
    public async Task Report_validation_and_ownership()
    {
        var scout = TestUser.With("Scout"); var other = TestUser.With("Scout");
        var cid = await NewCandidateAsync(scout);
        var bad = await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(Guid.NewGuid(), cid, overall: 11));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("scouting.report.rating_range", (await bad.Body()).GetProperty("code").GetString());
        var unk = await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(Guid.NewGuid(), cid, ratings: new() { ["nope"] = 5 }));
        Assert.Equal("scouting.report.criterion_unknown", (await unk.Body()).GetProperty("code").GetString());
        var ok = await (await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(Guid.NewGuid(), cid))).Body();
        var id = ok.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(other).Send(HttpMethod.Patch, $"/api/v1/scout-reports/{id}", new { comment = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(scout).Send(HttpMethod.Patch, $"/api/v1/scout-reports/{id}", new { comment = "оновлено", overallRating = 9 })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(Director).Send(HttpMethod.Patch, $"/api/v1/scout-reports/{id}", new { comment = "директор" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(other).Send(HttpMethod.Patch, $"/api/v1/candidates/{cid}", new { currentClub = "X" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(other).Send(HttpMethod.Delete, $"/api/v1/scout-reports/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await f.As(Director).Send(HttpMethod.Delete, $"/api/v1/candidates/{cid}")).StatusCode);
    }

    /// <summary>Довідник критеріїв: загальні + за групою позицій; uk/en назви.</summary>
    [Fact]
    public async Task Rating_criteria_are_seeded_per_position_group()
    {
        var all = await (await f.As(TestUser.With("Scout")).GetAsync("/api/v1/rating-criteria")).Body();
        Assert.True(all.GetArrayLength() >= 15);
        var gk = await (await f.As(TestUser.With("Scout")).GetAsync("/api/v1/rating-criteria?positionGroup=GK")).Body();
        var keys = gk.EnumerateArray().Select(x => x.GetProperty("key").GetString()).ToList();
        Assert.Contains("reflexes", keys); Assert.Contains("technique", keys); Assert.DoesNotContain("finishing", keys);
        Assert.False(string.IsNullOrEmpty(gk[0].GetProperty("nameEn").GetString()));
    }

    /// <summary>Порівняння 2–4 кандидатів шорт-листа за середніми оцінками з усіх звітів.</summary>
    [Fact]
    public async Task Compare_returns_average_ratings_over_all_reports()
    {
        var scout = TestUser.With("Scout");
        var a = await NewCandidateAsync(scout); var b = await NewCandidateAsync(scout); var c = await NewCandidateAsync(scout);
        await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(Guid.NewGuid(), a, 6, 7, new() { ["technique"] = 6 }));
        await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(Guid.NewGuid(), a, 8, 9, new() { ["technique"] = 8, ["pace"] = 9 }));
        await f.As(scout).Send(HttpMethod.Post, "/api/v1/scout-reports", Report(Guid.NewGuid(), b, 5, 5, new() { ["technique"] = 4 }));
        var sl = await (await f.As(Director).Send(HttpMethod.Post, "/api/v1/shortlists", new { title = "Нападники", position = "ST", season = "2026/27" })).Body();
        var id = sl.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await f.As(Director).Send(HttpMethod.Put, $"/api/v1/shortlists/{id}/items", new { items = new[] { new { candidateId = a, rank = 1, note = (string?)"топ" }, new { candidateId = b, rank = 2, note = (string?)null } } })).StatusCode);

        var cmp = await (await f.As(TestUser.With("Coach")).GetAsync($"/api/v1/shortlists/{id}/compare?candidateIds={a},{b}")).Body();
        var rows = cmp.GetProperty("candidates");
        Assert.Equal(7.0, rows[0].GetProperty("avgOverall").GetDouble());
        Assert.Equal(8.0, rows[0].GetProperty("avgPotential").GetDouble());
        Assert.Equal(7.0, rows[0].GetProperty("ratings").GetProperty("technique").GetDouble());
        Assert.Equal(2, rows[0].GetProperty("reports").GetInt32());
        Assert.Equal(4.0, rows[1].GetProperty("ratings").GetProperty("technique").GetDouble());
        Assert.Equal(2, cmp.GetProperty("criteria").GetArrayLength());

        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Director).GetAsync($"/api/v1/shortlists/{id}/compare?candidateIds={a}")).StatusCode);
        Assert.Equal((HttpStatusCode)422, (await f.As(Director).GetAsync($"/api/v1/shortlists/{id}/compare?candidateIds={a},{c}")).StatusCode);
        var detail = await (await f.As(Director).GetAsync($"/api/v1/shortlists/{id}")).Body();
        Assert.Equal(2, detail.GetProperty("items").GetArrayLength());
    }

    /// <summary>Гравець створюється з кандидата; кандидат отримує converted_player_id; дубль кандидата блокує звичайне створення.</summary>
    [Fact]
    public async Task Player_is_created_from_candidate_and_candidate_is_marked_converted()
    {
        var legal = TestUser.With("Legal");
        var last = "Перехід" + Guid.NewGuid().ToString("N")[..6];
        var cid = await NewCandidateAsync(Director, last);
        var team = (await (await f.As(TestUser.With("Admin")).Send(HttpMethod.Post, "/api/v1/teams", new { name = "S-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();

        var dup = await f.As(legal).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Кандидат", lastName = last, firstNameEn = "K", lastNameEn = "L", birthDate = "2004-04-04", nationalities = new[] { "UA" }, positions = new[] { "ST" }, teamId = team,
        });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal("team.player.duplicate_candidate", (await dup.Body()).GetProperty("code").GetString());

        var created = await f.As(legal).Send(HttpMethod.Post, $"/api/v1/players/from-candidate/{cid}", new { teamId = team, firstNameEn = "Kandydat", lastNameEn = "Perekhid", shirtNumber = 77 });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var pid = (await created.Body()).GetProperty("id").GetGuid();
        var cand = await (await f.As(Director).GetAsync($"/api/v1/candidates/{cid}")).Body();
        Assert.Equal(pid, cand.GetProperty("convertedPlayerId").GetGuid());
        Assert.Equal((HttpStatusCode)422, (await f.As(Director).Send(HttpMethod.Patch, $"/api/v1/candidates/{cid}", new { currentClub = "Y" })).StatusCode);
    }
}
