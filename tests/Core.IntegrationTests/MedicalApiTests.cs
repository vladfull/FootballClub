using System.Net;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Медичні дані, допуск, журнал доступу.</summary>
[Collection(CoreCollection.Name)]
public class MedicalApiTests(CoreFactory f)
{
    private static readonly string[] AllRoles =
        ["Admin", "Coach", "Medical", "SportsScience", "Scout", "SportingDirector", "Legal", "HR", "TicketManager", "Marketing", "Finance", "Executive", "Player", "Fan"];

    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");

    /// <summary>Команда, активний гравець і лікар цієї команди.</summary>
    private sealed record Setup(Guid TeamId, Guid PlayerId, TestUser Doctor);

    private async Task<Setup> NewPlayerAsync(string? lastName = null)
    {
        var team = (await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "M-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();
        var pr = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Тест", lastName = lastName ?? "Медичний" + Guid.NewGuid().ToString("N")[..5], firstNameEn = "Test", lastNameEn = "Medical", birthDate = "2000-02-02",
            nationalities = new[] { "UA" }, positions = new[] { "CM" }, teamId = team, passportNo = "MM" + Random.Shared.Next(100000, 999999),
        });
        Assert.Equal(HttpStatusCode.Created, pr.StatusCode);
        var p = await pr.Body();
        var id = p.GetProperty("id").GetGuid();
        var act = await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{id}", new { version = p.GetProperty("version").GetUInt32(), status = "Active" });
        Assert.Equal(HttpStatusCode.OK, act.StatusCode);
        return new Setup(team, id, TestUser.With("Medical").InTeams(team));
    }

    private async Task<Guid> OpenCaseAsync(Setup s, string severity = "Moderate", string diagnosis = "Розрив зв'язки (секретний діагноз)")
    {
        var r = await f.As(s.Doctor).Send(HttpMethod.Post, "/api/v1/medical/cases",
            new { playerId = s.PlayerId, caseType = "Injury", bodyArea = "Стегно", severity, diagnosis, mechanism = "Контакт", expectedReturnDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(28)) });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    /// <summary>Діагноз, механізм, нотатки й поля картки в БД — шифротекст; у відповіді Medical — відкритий текст; у журналі змін — маска.</summary>
    [Fact]
    public async Task Medical_fields_are_ciphertext_in_db_plain_for_medical_and_masked_in_audit()
    {
        var s = await NewPlayerAsync();
        var caseId = await OpenCaseAsync(s, diagnosis: "ДІАГНОЗ-ТЕСТ-123");
        var rec = await f.As(s.Doctor).Send(HttpMethod.Post, "/api/v1/medical/records",
            new { playerId = s.PlayerId, caseId, recordType = "Examination", clinicalNotes = "НОТАТКА-ТЕСТ-456" });
        Assert.Equal(HttpStatusCode.Created, rec.StatusCode);
        var card = await f.As(s.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/card", new { bloodType = "AB+", allergies = "ПЕНІЦИЛІН-ТЕСТ", chronicConditions = "нема" });
        Assert.Equal(HttpStatusCode.OK, card.StatusCode);

        foreach (var (table, col, id) in new[] { ("medical_cases", "diagnosis", $"id = '{caseId}'"), ("medical_cases", "mechanism", $"id = '{caseId}'"),
            ("medical_records", "clinical_notes", $"player_id = '{s.PlayerId}'"), ("medical_cards", "allergies", $"player_id = '{s.PlayerId}'"),
            ("medical_cards", "blood_type", $"player_id = '{s.PlayerId}'") })
        {
            var raw = (await f.QueryAsync($"SELECT {col} FROM medical.{table} WHERE {id}"))[0];
            Assert.StartsWith("enc:v1:t1:", raw);
            Assert.DoesNotContain("ТЕСТ", raw);
        }

        var api = await (await f.As(s.Doctor).GetAsync($"/api/v1/medical/cases/{caseId}")).Body();
        Assert.Equal("ДІАГНОЗ-ТЕСТ-123", api.GetProperty("diagnosis").GetString());

        var log = await f.QueryAsync($"SELECT changes::text FROM audit.change_log WHERE entity_id = '{caseId}'");
        Assert.NotEmpty(log);
        Assert.All(log, l => Assert.DoesNotContain("ДІАГНОЗ-ТЕСТ-123", l));
        Assert.Contains(log, l => l.Contains("<encrypted>"));
    }

    /// <summary>Матриця ролей для читання/запису медичного вмісту: лише Medical (з MFA), решта — 403.</summary>
    [Fact]
    public async Task Only_medical_with_mfa_reads_or_writes_medical_content()
    {
        var s = await NewPlayerAsync();
        var caseId = await OpenCaseAsync(s);
        var calls = new (HttpMethod M, string Url, object? Body)[]
        {
            (HttpMethod.Get, $"/api/v1/medical/players/{s.PlayerId}/card", null),
            (HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/card", new { bloodType = "0+" }),
            (HttpMethod.Get, "/api/v1/medical/cases", null),
            (HttpMethod.Get, $"/api/v1/medical/cases/{caseId}", null),
            (HttpMethod.Post, "/api/v1/medical/cases", new { playerId = s.PlayerId, caseType = "Illness", severity = "Mild", diagnosis = "ГРВІ" }),
            (HttpMethod.Get, $"/api/v1/medical/players/{s.PlayerId}/records", null),
            (HttpMethod.Post, "/api/v1/medical/records", new { playerId = s.PlayerId, recordType = "Note", clinicalNotes = "n" }),
            (HttpMethod.Get, "/api/v1/medical/checkups", null),
            (HttpMethod.Post, "/api/v1/medical/checkups", new { playerId = s.PlayerId, dueAt = DateTimeOffset.UtcNow.AddDays(1), kind = "FollowUp" }),
            (HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/clearance", new { status = "NotCleared", reasonPublic = "травма" }),
        };
        foreach (var role in AllRoles)
            foreach (var (m, url, body) in calls)
            {
                var user = role == "Medical" ? s.Doctor : TestUser.With(role).InTeams(s.TeamId);
                var r = await f.As(user).Send(m, url, body);
                if (role == "Medical") Assert.True((int)r.StatusCode is >= 200 and < 300, $"{role} {m} {url}: {(int)r.StatusCode}");
                else Assert.True(r.StatusCode == HttpStatusCode.Forbidden, $"{role} {m} {url}: очікувався 403, отримано {(int)r.StatusCode}");
            }
        var noMfa = await f.As(s.Doctor.WithoutMfa()).GetAsync("/api/v1/medical/cases");
        Assert.Equal(HttpStatusCode.Forbidden, noMfa.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).GetAsync("/api/v1/medical/cases")).StatusCode);
    }

    /// <summary>Лікар не бачить гравців чужої команди (призначення за командою).</summary>
    [Fact]
    public async Task Doctor_of_another_team_cannot_access_player()
    {
        var s = await NewPlayerAsync();
        var other = TestUser.With("Medical").InTeams(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(other).GetAsync($"/api/v1/medical/players/{s.PlayerId}/card")).StatusCode);
        var caseId = await OpenCaseAsync(s);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(other).GetAsync($"/api/v1/medical/cases/{caseId}")).StatusCode);
        var list = await (await f.As(other).GetAsync("/api/v1/medical/cases")).Body();
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), c => c.GetProperty("id").GetGuid() == caseId);
    }

    /// <summary>Кожне читання медичного вмісту потрапляє в audit.access_log.</summary>
    [Fact]
    public async Task Every_read_of_medical_content_is_written_to_access_log()
    {
        var s = await NewPlayerAsync();
        var caseId = await OpenCaseAsync(s);
        var rec = await (await f.As(s.Doctor).Send(HttpMethod.Post, "/api/v1/medical/records", new { playerId = s.PlayerId, caseId, recordType = "Note", clinicalNotes = "n" })).Body();
        var recId = rec.GetProperty("id").GetGuid();
        var doctor = s.Doctor.Id;
        async Task<int> Count(string type, string id) =>
            int.Parse((await f.QueryAsync($"SELECT count(*) FROM audit.access_log WHERE user_id = '{doctor}' AND resource_type = '{type}' AND resource_id = '{id}'"))[0]);

        Assert.Equal(0, await Count("MedicalCase", caseId.ToString()));
        await f.As(s.Doctor).GetAsync($"/api/v1/medical/cases/{caseId}");
        Assert.Equal(1, await Count("MedicalCase", caseId.ToString()));
        await f.As(s.Doctor).GetAsync("/api/v1/medical/cases");
        Assert.Equal(2, await Count("MedicalCase", caseId.ToString()));
        await f.As(s.Doctor).GetAsync($"/api/v1/medical/players/{s.PlayerId}/records");
        Assert.Equal(1, await Count("MedicalRecord", recId.ToString()));
        await f.As(s.Doctor).GetAsync($"/api/v1/medical/players/{s.PlayerId}/card");
        Assert.Equal(1, await Count("MedicalCard", s.PlayerId.ToString()));
        await f.As(TestUser.With("Coach").InTeams(s.TeamId)).GetAsync($"/api/v1/medical/cases/{caseId}");
        Assert.Equal(2, await Count("MedicalCase", caseId.ToString()));
    }

    /// <summary>Запис не редагується й не видаляється; анулювання вимагає пояснення й можливе один раз.</summary>
    [Fact]
    public async Task Records_are_append_only_and_void_requires_reason()
    {
        var s = await NewPlayerAsync();
        var rec = await (await f.As(s.Doctor).Send(HttpMethod.Post, "/api/v1/medical/records", new { playerId = s.PlayerId, recordType = "Examination", clinicalNotes = "огляд" })).Body();
        var id = rec.GetProperty("id").GetGuid();
        Assert.True((int)(await f.As(s.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/records/{id}", new { clinicalNotes = "x" })).StatusCode is 404 or 405);
        Assert.True((int)(await f.As(s.Doctor).Send(HttpMethod.Delete, $"/api/v1/medical/records/{id}")).StatusCode is 404 or 405);
        var bad = await f.As(s.Doctor).Send(HttpMethod.Post, $"/api/v1/medical/records/{id}/void", new { reason = "  " });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("medical.void_reason_required", (await bad.Body()).GetProperty("code").GetString());
        var ok = await f.As(s.Doctor).Send(HttpMethod.Post, $"/api/v1/medical/records/{id}/void", new { reason = "Помилковий запис" });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await ok.Body();
        Assert.Equal("Помилковий запис", body.GetProperty("voidReason").GetString());
        Assert.Equal(s.Doctor.Id, body.GetProperty("voidedBy").GetGuid());
        Assert.Equal(HttpStatusCode.Conflict, (await f.As(s.Doctor).Send(HttpMethod.Post, $"/api/v1/medical/records/{id}/void", new { reason = "ще раз" })).StatusCode);
        var list = await (await f.As(s.Doctor).GetAsync($"/api/v1/medical/players/{s.PlayerId}/records")).Body();
        Assert.Contains(list.EnumerateArray(), r => r.GetProperty("id").GetGuid() == id && r.GetProperty("voidedAt").ValueKind != System.Text.Json.JsonValueKind.Null);
    }

    /// <summary>Moderate-випадок → NotCleared; NotCleared → Cleared відхиляється 422 <c>medical.invalid_transition</c>.</summary>
    [Fact]
    public async Task Scenario_13_3_not_cleared_then_direct_cleared_is_rejected()
    {
        var s = await NewPlayerAsync();
        var caseId = await OpenCaseAsync(s);
        var nc = await f.As(s.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/clearance",
            new { status = "NotCleared", reasonPublic = "травма стегна", expectedReturnDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(28)), caseId });
        Assert.Equal(HttpStatusCode.OK, nc.StatusCode);
        var body = await nc.Body();
        Assert.Equal("NotCleared", body.GetProperty("status").GetString());
        Assert.DoesNotContain("секретний", body.ToString());
        var bad = await f.As(s.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/clearance", new { status = "Cleared" });
        Assert.Equal((HttpStatusCode)422, bad.StatusCode);
        Assert.Equal("medical.invalid_transition", (await bad.Body()).GetProperty("code").GetString());
    }

    /// <summary>LimitedClearance → Cleared закриває випадок; зміна пише change_log з причиною (без діагнозу) та подію core.clearance.changed без діагнозу.</summary>
    [Fact]
    public async Task Clearance_change_audits_publishes_event_without_diagnosis_and_closes_case()
    {
        var s = await NewPlayerAsync();
        var caseId = await OpenCaseAsync(s, "Mild", "ВНУТРІШНІЙ-ДІАГНОЗ-777");
        var url = $"/api/v1/medical/players/{s.PlayerId}/clearance";
        Assert.Equal(HttpStatusCode.OK, (await f.As(s.Doctor).Send(HttpMethod.Put, url, new { status = "LimitedClearance", restrictions = "без контактних вправ", reasonPublic = "відновлення", reason = "Погоджено лікарем" })).StatusCode);

        var chg = await f.QueryAsync($"SELECT action || '|' || coalesce(reason,'') || '|' || changes::text FROM audit.change_log WHERE entity_type = 'ClearanceStatus' AND entity_id = '{s.PlayerId}'");
        Assert.Single(chg);
        Assert.Contains("StatusChanged|Погоджено лікарем|", chg[0]);
        Assert.DoesNotContain("ДІАГНОЗ", chg[0]);

        var ev = await f.QueryAsync($"SELECT payload::text FROM messaging.outbox_messages WHERE type = 'core.clearance.changed' AND payload::text LIKE '%{s.PlayerId}%'");
        Assert.Single(ev);
        Assert.Matches("\"status\": ?\"LimitedClearance\"", ev[0]);
        Assert.DoesNotContain("ДІАГНОЗ", ev[0]);

        Assert.Equal(HttpStatusCode.OK, (await f.As(s.Doctor).Send(HttpMethod.Put, url, new { status = "Cleared" })).StatusCode);
        var c = await (await f.As(s.Doctor).GetAsync($"/api/v1/medical/cases/{caseId}")).Body();
        Assert.Equal("Closed", c.GetProperty("status").GetString());
        Assert.Equal(2, (await f.QueryAsync($"SELECT 1 FROM messaging.outbox_messages WHERE type = 'core.clearance.changed' AND payload::text LIKE '%{s.PlayerId}%'")).Count);
    }

    /// <summary>IndividualTraining → LimitedClearance потребує погодження тренера (працівник відділу Coaching з обліковим записом).</summary>
    [Fact]
    public async Task Individual_training_to_limited_requires_coach_approval()
    {
        var s = await NewPlayerAsync();
        var coachUser = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/staff",
            new { userId = coachUser, firstName = "Фіз", lastName = "Тренер", position = "Тренер з фізпідготовки", department = "Coaching", teamIds = new[] { s.TeamId } })).StatusCode);
        await OpenCaseAsync(s);
        var url = $"/api/v1/medical/players/{s.PlayerId}/clearance";
        await f.As(s.Doctor).Send(HttpMethod.Put, url, new { status = "NotCleared", reasonPublic = "травма" });
        await f.As(s.Doctor).Send(HttpMethod.Put, url, new { status = "IndividualTraining" });
        var noApproval = await f.As(s.Doctor).Send(HttpMethod.Put, url, new { status = "LimitedClearance", restrictions = "r" });
        Assert.Equal((HttpStatusCode)422, noApproval.StatusCode);
        var stranger = await f.As(s.Doctor).Send(HttpMethod.Put, url, new { status = "LimitedClearance", restrictions = "r", approvedBy = Guid.NewGuid() });
        Assert.Equal((HttpStatusCode)422, stranger.StatusCode);
        var ok = await f.As(s.Doctor).Send(HttpMethod.Put, url, new { status = "LimitedClearance", restrictions = "r", approvedBy = coachUser });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    /// <summary>Відсутність довше 21 дня → сповіщення SportingDirector; коротша → ні.</summary>
    [Fact]
    public async Task Long_absence_notifies_sporting_director_only_when_over_21_days()
    {
        var director = Guid.NewGuid();
        await f.As(Admin).Send(HttpMethod.Post, "/api/v1/staff",
            new { userId = director, firstName = "Спорт", lastName = "Директор", position = "Спортивний директор", department = "Management", teamIds = Array.Empty<Guid>() });
        var shortCase = await NewPlayerAsync(); var longCase = await NewPlayerAsync();
        await OpenCaseAsync(shortCase); await OpenCaseAsync(longCase);
        async Task Put(Setup s, int days) => Assert.Equal(HttpStatusCode.OK, (await f.As(s.Doctor).Send(HttpMethod.Put,
            $"/api/v1/medical/players/{s.PlayerId}/clearance", new { status = "NotCleared", reasonPublic = "травма", expectedReturnDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(days)) })).StatusCode);
        await Put(shortCase, 21);
        Assert.Empty(await f.QueryAsync($"SELECT 1 FROM notifications.user_notifications WHERE user_id = '{director}'"));
        await Put(longCase, 28);
        var n = await f.QueryAsync($"SELECT title_key || '|' || payload::text FROM notifications.user_notifications WHERE user_id = '{director}'");
        Assert.Single(n);
        Assert.StartsWith("notification.long_absence|", n[0]);
        Assert.DoesNotContain("діагноз", n[0], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>GET /clearance: тренер бачить статус і причину без діагнозу та без доступу до чужої команди; Executive — лише агрегати.</summary>
    [Fact]
    public async Task Clearance_list_exposes_no_diagnosis_and_respects_scope()
    {
        var s = await NewPlayerAsync();
        await OpenCaseAsync(s, diagnosis: "ПРИХОВАНО-999");
        await f.As(s.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/clearance", new { status = "NotCleared", reasonPublic = "травма стегна" });
        var coach = TestUser.With("Coach").InTeams(s.TeamId);
        var r = await f.As(coach).GetAsync($"/api/v1/clearance?teamId={s.TeamId}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var text = await r.Content.ReadAsStringAsync();
        Assert.Contains("травма стегна", text);
        Assert.Contains("NotCleared", text);
        Assert.DoesNotContain("ПРИХОВАНО", text);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Coach").InTeams(Guid.NewGuid())).GetAsync($"/api/v1/clearance?teamId={s.TeamId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Scout")).GetAsync($"/api/v1/clearance?teamId={s.TeamId}")).StatusCode);
        var exec = TestUser.With("Executive");
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(exec).GetAsync($"/api/v1/clearance?teamId={s.TeamId}")).StatusCode);
        var sum = await (await f.As(exec).GetAsync($"/api/v1/clearance/summary?teamId={s.TeamId}")).Body();
        Assert.Equal(1, sum.GetProperty("byStatus").GetProperty("NotCleared").GetInt32());
        Assert.DoesNotContain("Медичний", sum.ToString());
    }

    /// <summary>Закрити випадок, що обмежує допуск, не можна; після повернення в Cleared випадок уже закритий.</summary>
    [Fact]
    public async Task Case_that_blocks_clearance_cannot_be_closed_manually()
    {
        var s = await NewPlayerAsync();
        var caseId = await OpenCaseAsync(s);
        await f.As(s.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/clearance", new { status = "NotCleared", reasonPublic = "травма" });
        var r = await f.As(s.Doctor).Send(HttpMethod.Post, $"/api/v1/medical/cases/{caseId}/close");
        Assert.Equal((HttpStatusCode)422, r.StatusCode);
        Assert.Equal("medical.case_blocks_clearance", (await r.Body()).GetProperty("code").GetString());
    }

    /// <summary>SportingDirector, Coach і Medical бачать у історії гравця хронологію допуску з автором і причиною, без діагнозу; Scout/Legal без медичної частини.</summary>
    [Fact]
    public async Task Player_history_contains_clearance_chronology_without_diagnosis()
    {
        var s = await NewPlayerAsync();
        await OpenCaseAsync(s, diagnosis: "СЕКРЕТНИЙ-13-4");
        await f.As(s.Doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{s.PlayerId}/clearance", new { status = "NotCleared", reasonPublic = "травма стегна", reason = "Огляд лікаря" });
        foreach (var role in new[] { "SportingDirector", "Coach", "Medical" })
        {
            var h = await f.As(TestUser.With(role).InTeams(s.TeamId)).GetAsync($"/api/v1/players/{s.PlayerId}/history");
            Assert.Equal(HttpStatusCode.OK, h.StatusCode);
            var text = await h.Content.ReadAsStringAsync();
            Assert.Contains("ClearanceStatus", text);
            Assert.Contains("Огляд лікаря", text);
            Assert.Contains(s.Doctor.Id.ToString(), text);
            Assert.DoesNotContain("СЕКРЕТНИЙ", text);
        }
        var legal = await f.As(TestUser.With("Legal")).GetAsync($"/api/v1/players/{s.PlayerId}/history");
        Assert.Equal(HttpStatusCode.OK, legal.StatusCode);
        Assert.DoesNotContain("ClearanceStatus", await legal.Content.ReadAsStringAsync());
    }
}
