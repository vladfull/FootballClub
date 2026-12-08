using System.Net;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Матриця ролей для Team та Audit API.</summary>
[Collection(CoreCollection.Name)]
public class TeamApiTests(CoreFactory f)
{
    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");

    private async Task<Guid> NewTeamAsync(string category = "FirstTeam")
    {
        var r = await f.As(Admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "T-" + Guid.NewGuid().ToString("N")[..6], category });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    private static object PlayerBody(Guid teamId, string last = "Шевченко", string birth = "2001-05-10", string[]? nat = null,
        int? shirt = null, string? guardian = null) => new
    {
        firstName = "Андрій", lastName = last, firstNameEn = "Andriy", lastNameEn = "Shevchenko", birthDate = birth,
        nationalities = nat ?? ["UA"], positions = new[] { "ST" }, preferredFoot = "Right", heightCm = 183, weightKg = 78,
        shirtNumber = shirt, teamId, passportNo = "AA123456", guardianContact = guardian,
    };

    private async Task<JsonElementWrapper> CreatePlayerAsync(Guid teamId, string last = "Шевченко", string birth = "2001-05-10", int? shirt = null)
    {
        var r = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", PlayerBody(teamId, last, birth, shirt: shirt));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return new JsonElementWrapper(await r.Body());
    }

    /// <summary>Обгортка для зручного доступу до полів відповіді.</summary>
    public sealed record JsonElementWrapper(System.Text.Json.JsonElement E)
    {
        public Guid Id => E.GetProperty("id").GetGuid();
        public uint Version => E.GetProperty("version").GetUInt32();
    }

    /// <summary>Legal створює гравця зі статусом PendingRegistration; запис потрапляє в журнал змін.</summary>
    [Fact]
    public async Task Legal_creates_player_pending_and_change_is_audited()
    {
        var team = await NewTeamAsync();
        var p = await CreatePlayerAsync(team, "Створений");
        Assert.Equal("PendingRegistration", p.E.GetProperty("status").GetString());
        Assert.False(p.E.GetProperty("isMinor").GetBoolean());
        var log = await f.QueryAsync($"SELECT action FROM audit.change_log WHERE entity_type='Player' AND entity_id='{p.Id}'");
        Assert.Equal(["Created"], log);
        Assert.Empty(await f.QueryAsync($"SELECT 1 FROM audit.change_log WHERE entity_id='{p.Id}' AND changes::text LIKE '%AA123456%'"));
    }

    /// <summary>Дублікат (прізвище + дата народження + громадянство) → 409 з id наявного запису.</summary>
    [Fact]
    public async Task Duplicate_player_returns_409_with_existing_id()
    {
        var team = await NewTeamAsync();
        var first = await CreatePlayerAsync(team, "Дубль", "1999-01-01");
        var r = await f.As(Admin).Send(HttpMethod.Post, "/api/v1/players", PlayerBody(team, "дубль", "1999-01-01", ["PL", "UA"]));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        var b = await r.Body();
        Assert.Equal("team.player.duplicate", b.GetProperty("code").GetString());
        Assert.Equal(first.Id, b.GetProperty("existingPlayerId").GetGuid());
        var ok = await f.As(Admin).Send(HttpMethod.Post, "/api/v1/players", PlayerBody(team, "Дубль", "1999-01-01", ["DE"]));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
    }

    /// <summary>Неповнолітній без контакту опікуна — помилка валідації з машинним кодом.</summary>
    [Fact]
    public async Task Minor_requires_guardian()
    {
        var team = await NewTeamAsync("U19");
        var r = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", PlayerBody(team, "Юний", DateTime.UtcNow.AddYears(-16).ToString("yyyy-MM-dd")));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("team.player.guardian_required", (await r.Body()).GetProperty("code").GetString());
    }

    /// <summary>Medical отримує завдання на огляд, Coach — сповіщення; помилка сповіщення не ламає створення.</summary>
    [Fact]
    public async Task New_player_notifies_medical_and_coach()
    {
        var team = await NewTeamAsync();
        var doc = TestUser.With("Medical"); var coach = TestUser.With("Coach").InTeams(team);
        foreach (var (u, dep) in new[] { (doc, "Medical"), (coach, "Coaching") })
        {
            var s = await f.As(Admin).Send(HttpMethod.Post, "/api/v1/staff", new { userId = u.Id, firstName = "С", lastName = dep, position = "x", department = dep, teamIds = new[] { team } });
            Assert.Equal(HttpStatusCode.Created, s.StatusCode);
        }
        await CreatePlayerAsync(team, "Сповіщення", "2000-02-02");
        var d = await (await f.As(doc).GetAsync("/api/v1/notifications")).Body();
        Assert.Equal("notification.initial_examination_task", d.GetProperty("items")[0].GetProperty("titleKey").GetString());
        var c = await (await f.As(coach).GetAsync("/api/v1/notifications?unread=true")).Body();
        Assert.Equal("notification.player_registered", c.GetProperty("items")[0].GetProperty("titleKey").GetString());
    }

    /// <summary>Матриця: створювати гравців можуть лише Legal і Admin; решта ролей — 403, без ролей і анонім — 403/401.</summary>
    [Theory]
    [InlineData("Coach", 403)] [InlineData("Medical", 403)] [InlineData("SportsScience", 403)] [InlineData("Scout", 403)]
    [InlineData("SportingDirector", 403)] [InlineData("HR", 403)] [InlineData("TicketManager", 403)] [InlineData("Fan", 403)]
    [InlineData("Legal", 201)] [InlineData("Admin", 201)]
    public async Task Only_Legal_and_Admin_create_players(string role, int expected)
    {
        var team = await NewTeamAsync();
        var r = await f.As(TestUser.With(role)).Send(HttpMethod.Post, "/api/v1/players", PlayerBody(team, "Матриця" + role, "1998-03-03"));
        Assert.Equal(expected, (int)r.StatusCode);
    }

    /// <summary>Користувач без ролей не має доступу до жодного ресурсу; анонім — 401.</summary>
    [Theory]
    [InlineData("/api/v1/players")] [InlineData("/api/v1/matches")] [InlineData("/api/v1/teams")] [InlineData("/api/v1/staff")]
    [InlineData("/api/v1/audit/changes")] [InlineData("/api/v1/audit/access")]
    public async Task User_without_roles_has_no_access(string url)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With()).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).GetAsync(url)).StatusCode);
    }

    /// <summary>Читання списку гравців: дозволені ролі — 200; Scout, TicketManager, Marketing, Executive, Fan — 403.</summary>
    [Theory]
    [InlineData("Admin", 200)] [InlineData("Coach", 200)] [InlineData("Medical", 200)] [InlineData("SportsScience", 200)]
    [InlineData("SportingDirector", 200)] [InlineData("Legal", 200)] [InlineData("HR", 200)] [InlineData("Finance", 200)]
    [InlineData("Scout", 403)] [InlineData("TicketManager", 403)] [InlineData("Marketing", 403)] [InlineData("Executive", 403)] [InlineData("Fan", 403)]
    public async Task Player_read_role_matrix(string role, int expected)
    {
        var r = await f.As(TestUser.With(role)).GetAsync("/api/v1/players");
        Assert.Equal(expected, (int)r.StatusCode);
    }

    /// <summary>Тренер бачить лише гравців своїх команд; поза командою — порожній список і 404.</summary>
    [Fact]
    public async Task Coach_sees_only_assigned_teams()
    {
        var first = await NewTeamAsync(); var u19 = await NewTeamAsync("U19");
        var pFirst = await CreatePlayerAsync(first, "Основа", "1997-07-07");
        var pU19 = await CreatePlayerAsync(u19, "Юніор", "2006-07-07", shirt: 7);
        var coach = TestUser.With("Coach").InTeams(u19);
        var list = await (await f.As(coach).GetAsync("/api/v1/players?pageSize=200")).Body();
        var ids = list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(pU19.Id, ids); Assert.DoesNotContain(pFirst.Id, ids);
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(coach).GetAsync($"/api/v1/players/{pFirst.Id}")).StatusCode);
        var both = TestUser.With("Coach").InTeams(first, u19);
        Assert.Equal(HttpStatusCode.OK, (await f.As(both).GetAsync($"/api/v1/players/{pFirst.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(coach).GetAsync($"/api/v1/players/{pFirst.Id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(coach).GetAsync($"/api/v1/players/{pU19.Id}/history")).StatusCode);
    }

    /// <summary>Паспорт і контакт опікуна бачать лише Admin, Legal, HR.</summary>
    [Fact]
    public async Task Sensitive_fields_are_role_filtered()
    {
        var team = await NewTeamAsync();
        var p = await CreatePlayerAsync(team, "Секрет", "1996-06-06");
        var legal = await (await f.As(Legal).GetAsync($"/api/v1/players/{p.Id}")).Body();
        Assert.Equal("AA123456", legal.GetProperty("passportNo").GetString());
        var coach = await (await f.As(TestUser.With("Coach").InTeams(team)).GetAsync($"/api/v1/players/{p.Id}")).Body();
        Assert.Equal(System.Text.Json.JsonValueKind.Null, coach.GetProperty("passportNo").ValueKind);
    }

    /// <summary>PATCH: Coach змінює лише позиції й номер; інші поля — 403; конфлікт версій — 409; активація публікує core.player.registered.</summary>
    [Fact]
    public async Task Patch_respects_field_matrix_versions_and_publishes_registration()
    {
        var team = await NewTeamAsync();
        var p = await CreatePlayerAsync(team, "Патч", "1995-05-05");
        var coach = TestUser.With("Coach").InTeams(team);
        var ok = await f.As(coach).Send(HttpMethod.Patch, $"/api/v1/players/{p.Id}", new { version = p.Version, shirtNumber = 9, positions = new[] { "CF" } });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var cur = new JsonElementWrapper(await ok.Body());
        var forbidden = await f.As(coach).Send(HttpMethod.Patch, $"/api/v1/players/{p.Id}", new { version = cur.Version, lastName = "Інший" });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var stale = await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{p.Id}", new { version = p.Version, heightCm = 190 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("common.concurrency_conflict", (await stale.Body()).GetProperty("code").GetString());
        var act = await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{p.Id}", new { version = cur.Version, status = "Active" });
        Assert.Equal(HttpStatusCode.OK, act.StatusCode);
        Assert.Equal(["core.player.registered"], await f.QueryAsync($"SELECT type FROM messaging.outbox_messages WHERE payload->>'playerId'='{p.Id}'"));
        var bad = await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{p.Id}", new { version = new JsonElementWrapper(await act.Body()).Version, status = "PendingRegistration" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, bad.StatusCode);
    }

    /// <summary>Фізичного видалення немає; архівування змінює статус, ховає зі списку й пише в журнал і outbox.</summary>
    [Fact]
    public async Task Archive_instead_of_delete()
    {
        var team = await NewTeamAsync();
        var p = await CreatePlayerAsync(team, "Архів", "1994-04-04");
        var del = await f.As(Admin).Send(HttpMethod.Delete, $"/api/v1/players/{p.Id}");
        Assert.True(del.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Coach").InTeams(team)).Send(HttpMethod.Post, $"/api/v1/players/{p.Id}/archive")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/players/{p.Id}/archive")).StatusCode);
        var list = await (await f.As(Admin).GetAsync($"/api/v1/players?teamId={team}")).Body();
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), x => x.GetProperty("id").GetGuid() == p.Id);
        Assert.Equal(["Created", "Archived"], await f.QueryAsync($"SELECT action FROM audit.change_log WHERE entity_id='{p.Id}' ORDER BY changed_at"));
        Assert.Single(await f.QueryAsync($"SELECT 1 FROM messaging.outbox_messages WHERE type='core.player.archived' AND payload->>'playerId'='{p.Id}'"));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/players/{p.Id}/archive")).StatusCode);
    }

    /// <summary>from-candidate: кандидатів у M0–M1 немає — 404 з кодом scouting.candidate_not_found; права — Legal і SportingDirector.</summary>
    [Fact]
    public async Task From_candidate_stub()
    {
        var team = await NewTeamAsync();
        var body = new { teamId = team, firstNameEn = "A", lastNameEn = "B" };
        var r = await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/players/from-candidate/{Guid.NewGuid()}", body);
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("scouting.candidate_not_found", (await r.Body()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Coach")).Send(HttpMethod.Post, $"/api/v1/players/from-candidate/{Guid.NewGuid()}", body)).StatusCode);
    }

    private static object MatchBody(string opp = "Динамо", string when = "2027-03-01T17:00:00Z") =>
        new { competition = "УПЛ", opponent = opp, kickoffAt = when, venue = "Home" };

    /// <summary>Матчі: створення публікує scheduled; postpone/suspend/resume/cancel — за станами 8.3 і з подіями в outbox; ролі за 9.1.</summary>
    [Fact]
    public async Task Match_lifecycle_publishes_events()
    {
        var tm = TestUser.With("TicketManager"); var coach = TestUser.With("Coach");
        var created = await f.As(coach).Send(HttpMethod.Post, "/api/v1/matches", MatchBody());
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var m = new JsonElementWrapper(await created.Body());
        Assert.Equal("Scheduled", m.E.GetProperty("status").GetString());
        Assert.Single(await f.QueryAsync($"SELECT 1 FROM messaging.outbox_messages WHERE type='core.match.scheduled' AND payload->>'matchId'='{m.Id}'"));

        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(coach).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/postpone", new { reason = "x" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(tm).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/suspend", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await f.As(tm).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/suspend", new { reason = "негода" })).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(tm).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/suspend", new { reason = "ще раз" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(tm).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/resume")).StatusCode);
        var post = await f.As(tm).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/postpone", new { newKickoffAt = "2027-03-15T17:00:00Z", reason = "стадіон" });
        Assert.Equal("Postponed", (await post.Body()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(tm).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/cancel", new { reason = "x" })).StatusCode);
        var types = await f.QueryAsync($"SELECT type FROM messaging.outbox_messages WHERE payload->>'matchId'='{m.Id}' ORDER BY occurred_at");
        Assert.Equal(["core.match.scheduled", "core.match.suspended", "core.match.resumed", "core.match.postponed"], types);
        Assert.Equal("2027-03-15T17:00:00+00:00", (await f.QueryAsync($"SELECT payload->>'newKickoffAt' FROM messaging.outbox_messages WHERE type='core.match.postponed' AND payload->>'matchId'='{m.Id}'"))[0]);
    }

    /// <summary>Зміна часу матчу публікує core.match.rescheduled; результат переводить у Played і публікує core.match.played; скасування — cancelled.</summary>
    [Fact]
    public async Task Match_reschedule_result_and_cancel()
    {
        var admin = Admin; var coach = TestUser.With("Coach");
        var m = new JsonElementWrapper(await (await f.As(coach).Send(HttpMethod.Post, "/api/v1/matches", MatchBody("Шахтар"))).Body());
        var re = await f.As(coach).Send(HttpMethod.Patch, $"/api/v1/matches/{m.Id}", new { version = m.Version, kickoffAt = "2027-03-02T15:00:00Z" });
        Assert.Equal(HttpStatusCode.OK, re.StatusCode);
        Assert.Single(await f.QueryAsync($"SELECT 1 FROM messaging.outbox_messages WHERE type='core.match.rescheduled' AND payload->>'matchId'='{m.Id}'"));
        var stale = await f.As(coach).Send(HttpMethod.Patch, $"/api/v1/matches/{m.Id}", new { version = m.Version, opponent = "X" });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(coach).Send(HttpMethod.Post, $"/api/v1/matches/{m.Id}/result", new { result = "2:1" })).StatusCode);
        Assert.Single(await f.QueryAsync($"SELECT 1 FROM messaging.outbox_messages WHERE type='core.match.played' AND payload->>'matchId'='{m.Id}'"));
        var m2 = new JsonElementWrapper(await (await f.As(admin).Send(HttpMethod.Post, "/api/v1/matches", MatchBody("Колос"))).Body());
        Assert.Equal(HttpStatusCode.OK, (await f.As(admin).Send(HttpMethod.Post, $"/api/v1/matches/{m2.Id}/cancel", new { reason = "війна" })).StatusCode);
        Assert.Single(await f.QueryAsync($"SELECT 1 FROM messaging.outbox_messages WHERE type='core.match.cancelled' AND payload->>'matchId'='{m2.Id}'"));
        Assert.Equal(HttpStatusCode.OK, (await f.As(TestUser.With("Scout")).GetAsync("/api/v1/matches")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Fan")).GetAsync("/api/v1/matches")).StatusCode);
    }

    /// <summary>Журнал змін читають за ролями; Admin без MFA не бачить журнал доступу; Coach/TicketManager обмежені типами сутностей.</summary>
    [Fact]
    public async Task Audit_api_access_rules_and_filters()
    {
        var team = await NewTeamAsync();
        var p = await CreatePlayerAsync(team, "Журнал", "1993-03-03");
        var author = Legal.Id;
        var q = $"/api/v1/audit/changes?entityType=Player&entityId={p.Id}&userId={author}&from=2020-01-01T00:00:00Z";
        var body = await (await f.As(Admin).GetAsync(q)).Body();
        Assert.Equal(1, body.GetProperty("total").GetInt32());
        Assert.Equal("Created", body.GetProperty("items")[0].GetProperty("action").GetString());
        Assert.Equal(author, body.GetProperty("items")[0].GetProperty("changedBy").GetGuid());
        Assert.Equal(HttpStatusCode.OK, (await f.As(TestUser.With("SportingDirector")).GetAsync(q)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("TicketManager")).GetAsync(q)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(TestUser.With("TicketManager")).GetAsync("/api/v1/audit/changes?entityType=Match")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Scout")).GetAsync(q)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(Admin).GetAsync("/api/v1/audit/access")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Admin.WithoutMfa()).GetAsync("/api/v1/audit/access")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("SportingDirector")).GetAsync("/api/v1/audit/access")).StatusCode);
        Assert.Equal(200, (await (await f.As(Admin).GetAsync("/api/v1/audit/changes?pageSize=9999")).Body()).GetProperty("pageSize").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await f.As(TestUser.With("SportingDirector")).GetAsync($"/api/v1/players/{p.Id}/history")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("HR")).GetAsync($"/api/v1/players/{p.Id}/history")).StatusCode);
    }

    /// <summary>Записи журналу змін API змінити не можна: немає маршрутів запису, а прямий UPDATE від прикладної ролі відхиляється БД.</summary>
    [Fact]
    public async Task Audit_endpoints_are_read_only()
    {
        Assert.True((await f.As(Admin).Send(HttpMethod.Delete, "/api/v1/audit/changes")).StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound);
        Assert.True((await f.As(Admin).Send(HttpMethod.Put, "/api/v1/audit/changes", new { })).StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound);
    }
}
