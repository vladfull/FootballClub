using System.Net;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Планування тренувань, копіювання, правила скасування й видалення, попередження про допуск.</summary>
[Collection(CoreCollection.Name)]
public class TrainingApiTests(CoreFactory f)
{
    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");

    private async Task<Guid> NewTeamAsync() =>
        (await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "T-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();

    private async Task<Guid> NewPlayerAsync(Guid teamId)
    {
        var pr = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Тест", lastName = "Тренув" + Guid.NewGuid().ToString("N")[..5], firstNameEn = "Test", lastNameEn = "Train", birthDate = "2000-02-02",
            nationalities = new[] { "UA" }, positions = new[] { "CM" }, teamId, passportNo = "TT" + Random.Shared.Next(100000, 999999),
        });
        Assert.Equal(HttpStatusCode.Created, pr.StatusCode);
        var p = await pr.Body(); var id = p.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{id}", new { version = p.GetProperty("version").GetUInt32(), status = "Active" })).StatusCode);
        return id;
    }

    private async Task<System.Text.Json.JsonElement> NewSessionAsync(TestUser coach, Guid team, DateTimeOffset startsAt, object? participants = null)
    {
        var r = await f.As(coach).Send(HttpMethod.Post, "/api/v1/sessions", new
        {
            teamId = team, startsAt, durationMin = 90, type = "Tactical",
            exercises = new[] { new { name = "Rondo", durationMin = 20, intensity = 5, plannedLoad = (int?)null }, new { name = "Game", durationMin = 30, intensity = 7, plannedLoad = (int?)null } },
            participants,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return await r.Body();
    }

    /// <summary>Створення рахує планове навантаження за вправами; тренер чужої команди отримує 403.</summary>
    [Fact]
    public async Task Create_computes_load_and_respects_team_scope()
    {
        var team = await NewTeamAsync(); var other = await NewTeamAsync();
        var coach = TestUser.With("Coach").InTeams(team);
        var s = await NewSessionAsync(coach, team, DateTimeOffset.UtcNow.AddDays(3));
        Assert.Equal(20 * 5 + 30 * 7, s.GetProperty("plannedLoad").GetInt32());
        Assert.Equal(2, s.GetProperty("exercises").GetArrayLength());
        var foreign = await f.As(TestUser.With("Coach").InTeams(other)).GetAsync($"/api/v1/sessions/{s.GetProperty("id").GetGuid()}");
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
    }

    /// <summary>Матриця ролей: Coach/SportsScience пишуть; Admin/Medical/SportingDirector читають; решта — 403; Executive — лише агрегат.</summary>
    [Fact]
    public async Task Role_matrix_for_training()
    {
        var team = await NewTeamAsync();
        var coach = TestUser.With("Coach").InTeams(team);
        var s = await NewSessionAsync(coach, team, DateTimeOffset.UtcNow.AddDays(3));
        var id = s.GetProperty("id").GetGuid();
        string[] all = ["Admin", "Coach", "Medical", "SportsScience", "Scout", "SportingDirector", "Legal", "HR", "TicketManager", "Marketing", "Finance", "Executive", "Player", "Fan"];
        string[] read = ["Admin", "Coach", "Medical", "SportsScience", "SportingDirector"];
        string[] write = ["Coach", "SportsScience"];
        foreach (var role in all)
        {
            var u = TestUser.With(role).InTeams(team);
            var g = await f.As(u).GetAsync($"/api/v1/sessions/{id}");
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, g.StatusCode);
            var w = await f.As(u).Send(HttpMethod.Post, "/api/v1/sessions", new { teamId = team, startsAt = DateTimeOffset.UtcNow.AddDays(9), durationMin = 60, type = "Recovery" });
            Assert.Equal(write.Contains(role) ? HttpStatusCode.Created : HttpStatusCode.Forbidden, w.StatusCode);
            var from = DateOnly.FromDateTime(DateTime.UtcNow); var to = from.AddDays(14);
            var a = await f.As(u).GetAsync($"/api/v1/training/summary?teamId={team}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
            Assert.Equal(role is "Executive" or "Admin" or "Coach" or "Medical" or "SportsScience" or "SportingDirector" ? HttpStatusCode.OK : HttpStatusCode.Forbidden, a.StatusCode);
        }
    }

    /// <summary>Гравець із LimitedClearance у складі дає попередження з обмеженнями, але без діагнозу.</summary>
    [Fact]
    public async Task Limited_clearance_player_gives_warning_without_diagnosis()
    {
        var team = await NewTeamAsync();
        var player = await NewPlayerAsync(team);
        var doctor = TestUser.With("Medical").InTeams(team);
        Assert.Equal(HttpStatusCode.Created, (await f.As(doctor).Send(HttpMethod.Post, "/api/v1/medical/cases",
            new { playerId = player, caseType = "Injury", bodyArea = "Стегно", severity = "Mild", diagnosis = "ТАЄМНИЙ-ДІАГНОЗ-42" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{player}/clearance",
            new { status = "LimitedClearance", restrictions = "без контактних вправ", reasonPublic = "відновлення" })).StatusCode);
        var coach = TestUser.With("Coach").InTeams(team);
        var s = await NewSessionAsync(coach, team, DateTimeOffset.UtcNow.AddDays(2), new[] { new { playerId = player, participation = "Full" } });
        var warns = s.GetProperty("warnings");
        Assert.Equal(1, warns.GetArrayLength());
        Assert.Equal("LimitedClearance", warns[0].GetProperty("status").GetString());
        Assert.Equal("без контактних вправ", warns[0].GetProperty("restrictions").GetString());
        Assert.DoesNotContain("ТАЄМНИЙ", s.ToString());
        var other = await NewTeamAsync(); var stranger = await NewPlayerAsync(other);
        var bad = await f.As(coach).Send(HttpMethod.Put, $"/api/v1/sessions/{s.GetProperty("id").GetGuid()}/participants", new { participants = new[] { new { playerId = stranger, participation = "Full" } } });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    /// <summary>Копіювання тижня зсуває тренування, вправи й учасників; скасовані не копіюються; копіювання тренування.</summary>
    [Fact]
    public async Task Copy_week_and_session_shift_dates()
    {
        var team = await NewTeamAsync(); var player = await NewPlayerAsync(team);
        var coach = TestUser.With("Coach").InTeams(team);
        var monday = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(14));
        var mc = await (await f.As(coach).Send(HttpMethod.Post, "/api/v1/microcycles", new { teamId = team, startDate = monday, endDate = monday.AddDays(6), goal = "Тиждень 1" })).Body();
        var mcId = mc.GetProperty("id").GetGuid();
        var t0 = new DateTimeOffset(monday.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero);
        var r = await f.As(coach).Send(HttpMethod.Post, "/api/v1/sessions", new
        {
            teamId = team, microcycleId = mcId, startsAt = t0, durationMin = 90, type = "Tactical",
            exercises = new[] { new { name = "A", durationMin = 10, intensity = 4, plannedLoad = (int?)null } },
            participants = new[] { new { playerId = player, participation = "Full" } },
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var cancelled = await (await f.As(coach).Send(HttpMethod.Post, "/api/v1/sessions", new { teamId = team, microcycleId = mcId, startsAt = t0.AddDays(1), durationMin = 60, type = "Recovery" })).Body();
        Assert.Equal(HttpStatusCode.OK, (await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{cancelled.GetProperty("id").GetGuid()}/cancel", new { reason = "Погода" })).StatusCode);

        var newStart = monday.AddDays(7);
        var cp = await f.As(coach).Send(HttpMethod.Post, $"/api/v1/microcycles/{mcId}/copy", new { startDate = newStart });
        Assert.Equal(HttpStatusCode.Created, cp.StatusCode);
        var copy = await cp.Body();
        Assert.Equal(mcId, copy.GetProperty("templateOf").GetGuid());
        var detail = await (await f.As(coach).GetAsync($"/api/v1/microcycles/{copy.GetProperty("id").GetGuid()}")).Body();
        var sessions = detail.GetProperty("sessions");
        Assert.Equal(1, sessions.GetArrayLength());
        Assert.Equal(t0.AddDays(7), sessions[0].GetProperty("startsAt").GetDateTimeOffset());
        var full = await (await f.As(coach).GetAsync($"/api/v1/sessions/{sessions[0].GetProperty("id").GetGuid()}")).Body();
        Assert.Equal(1, full.GetProperty("exercises").GetArrayLength());
        Assert.Equal(1, full.GetProperty("participants").GetArrayLength());
        Assert.Equal("Planned", full.GetProperty("status").GetString());

        var one = await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{sessions[0].GetProperty("id").GetGuid()}/copy", new { startsAt = t0.AddDays(20) });
        Assert.Equal(HttpStatusCode.Created, one.StatusCode);
        Assert.Equal(1, (await one.Body()).GetProperty("exercises").GetArrayLength());
    }

    /// <summary>Проведене тренування не видаляється й не скасовується; скасувати можна лише до початку; майбутнє — видаляється.</summary>
    [Fact]
    public async Task Played_session_cannot_be_deleted_or_cancelled()
    {
        var team = await NewTeamAsync();
        var coach = TestUser.With("Coach").InTeams(team);
        var past = await NewSessionAsync(coach, team, DateTimeOffset.UtcNow.AddHours(-3));
        var pid = past.GetProperty("id").GetGuid();

        var cancelStarted = await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{pid}/cancel", new { reason = "x" });
        Assert.Equal((HttpStatusCode)422, cancelStarted.StatusCode);
        Assert.Equal("training.session.cannot_cancel", (await cancelStarted.Body()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await f.As(coach).Send(HttpMethod.Delete, $"/api/v1/sessions/{pid}")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{pid}/complete")).StatusCode);
        var again = await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{pid}/complete");
        Assert.Equal((HttpStatusCode)422, again.StatusCode);
        Assert.Equal("training.session.cannot_complete", (await again.Body()).GetProperty("code").GetString());
        var del = await f.As(coach).Send(HttpMethod.Delete, $"/api/v1/sessions/{pid}");
        Assert.Equal(HttpStatusCode.Conflict, del.StatusCode);
        Assert.Equal("training.session.not_deletable", (await del.Body()).GetProperty("code").GetString());

        var future = await NewSessionAsync(coach, team, DateTimeOffset.UtcNow.AddDays(5));
        var fid = future.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{fid}/cancel", new { reason = "Дощ" })).StatusCode);
        var edit = await f.As(coach).Send(HttpMethod.Patch, $"/api/v1/sessions/{fid}", new { durationMin = 30 });
        Assert.Equal((HttpStatusCode)422, edit.StatusCode);

        var other = await NewSessionAsync(coach, team, DateTimeOffset.UtcNow.AddDays(6));
        Assert.Equal(HttpStatusCode.NoContent, (await f.As(coach).Send(HttpMethod.Delete, $"/api/v1/sessions/{other.GetProperty("id").GetGuid()}")).StatusCode);
    }

    /// <summary>Вправи перераховують планове навантаження; конкурентна зміна без актуальної версії дає 409.</summary>
    [Fact]
    public async Task Exercises_recalculate_load_and_version_conflict_returns_409()
    {
        var team = await NewTeamAsync();
        var coach = TestUser.With("Coach").InTeams(team);
        var s = await NewSessionAsync(coach, team, DateTimeOffset.UtcNow.AddDays(3));
        var id = s.GetProperty("id").GetGuid();
        var add = await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{id}/exercises", new { name = "Sprint", durationMin = 10, intensity = 9 });
        Assert.Equal(HttpStatusCode.Created, add.StatusCode);
        var cur = await (await f.As(coach).GetAsync($"/api/v1/sessions/{id}")).Body();
        Assert.Equal(100 + 210 + 90, cur.GetProperty("plannedLoad").GetInt32());
        var bad = await f.As(coach).Send(HttpMethod.Patch, $"/api/v1/sessions/{id}", new { version = cur.GetProperty("version").GetUInt32() + 1000, type = "Physical" });
        Assert.Equal(HttpStatusCode.Conflict, bad.StatusCode);
        var invalid = await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{id}/exercises", new { name = "X", durationMin = 10, intensity = 11 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    /// <summary>Копіювання тижня за командою створює мікроцикл і зсуває лише нескасовані тренування.</summary>
    [Fact]
    public async Task Copy_week_endpoint_creates_microcycle_and_shifts_sessions()
    {
        var team = await NewTeamAsync();
        var coach = TestUser.With("Coach").InTeams(team);
        var monday = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(28));
        var t0 = new DateTimeOffset(monday.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);
        await NewSessionAsync(coach, team, t0); await NewSessionAsync(coach, team, t0.AddDays(2));
        var gone = await NewSessionAsync(coach, team, t0.AddDays(3));
        await f.As(coach).Send(HttpMethod.Post, $"/api/v1/sessions/{gone.GetProperty("id").GetGuid()}/cancel", new { reason = "x" });
        var r = await f.As(coach).Send(HttpMethod.Post, "/api/v1/sessions/copy-week", new { teamId = team, from = monday, to = monday.AddDays(7) });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(2, (await r.Body()).GetProperty("copied").GetInt32());
        var list = await (await f.As(coach).GetAsync($"/api/v1/sessions?teamId={team}&from={Uri.EscapeDataString(t0.AddDays(7).ToString("O"))}&to={Uri.EscapeDataString(t0.AddDays(14).ToString("O"))}")).Body();
        Assert.Equal(2, list.GetArrayLength());
        var empty = await f.As(coach).Send(HttpMethod.Post, "/api/v1/sessions/copy-week", new { teamId = team, from = monday.AddDays(100), to = monday.AddDays(107) });
        Assert.Equal((HttpStatusCode)422, empty.StatusCode);
    }
}
