using System.Net;
using System.Text.Json;
using FootballClub.BuildingBlocks.Storage;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Запити суб'єктів даних — експорт (з підтвердженням медичної частини), анонімізація, строки зберігання.</summary>
[Collection(CoreCollection.Name)]
public class PrivacyTests(CoreFactory f)
{
    private const string Url = "/api/v1/admin/data-subject-requests";
    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");

    private async Task<(Guid TeamId, Guid PlayerId, TestUser Doctor)> NewPlayerWithMedicalAsync()
    {
        var team = (await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "P-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();
        var pr = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Персональний", lastName = "Суб'єкт" + Guid.NewGuid().ToString("N")[..5], firstNameEn = "Personal", lastNameEn = "Subject", birthDate = "1999-07-15",
            nationalities = new[] { "UA" }, positions = new[] { "CM" }, teamId = team, passportNo = "PP" + Random.Shared.Next(100000, 999999), guardianContact = "mama@example.com",
        });
        Assert.Equal(HttpStatusCode.Created, pr.StatusCode);
        var p = await pr.Body();
        var id = p.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{id}", new { version = p.GetProperty("version").GetUInt32(), status = "Active" })).StatusCode);
        var doctor = TestUser.With("Medical").InTeams(team);
        var c = await f.As(doctor).Send(HttpMethod.Post, "/api/v1/medical/cases",
            new { playerId = id, caseType = "Injury", bodyArea = "Стегно", severity = "Moderate", diagnosis = "ДІАГНОЗ-ЕКСПОРТ-777", mechanism = "Контакт", expectedReturnDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(10)) });
        Assert.Equal(HttpStatusCode.Created, c.StatusCode);
        return (team, id, doctor);
    }

    private async Task<string> ArchiveAsync(JsonElement dto)
    {
        var key = (await f.QueryAsync($"select archive_key from privacy.data_subject_requests where id = '{dto.GetProperty("id").GetGuid()}'"))[0];
        await using var s = (await f.Services.GetRequiredService<IObjectStorage>().OpenReadAsync(key, default))!;
        return await new StreamReader(s).ReadToEndAsync();
    }

    /// <summary>Експорт гравця: медична частина лише після підтвердження користувачем Medical; без нього Admin отримує стан очікування й жодного архіву.</summary>
    [Fact]
    public async Task Player_export_waits_for_medical_confirmation_then_includes_medical_section()
    {
        var s = await NewPlayerWithMedicalAsync();
        var create = await f.As(Admin).Send(HttpMethod.Post, Url, new { subjectType = "Player", subjectId = s.PlayerId, kind = "Export", reason = "Запит гравця" });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var dto = await create.Body();
        Assert.Equal("AwaitingMedicalConfirmation", dto.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, dto.GetProperty("downloadUrl").ValueKind);
        var id = dto.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Admin).Send(HttpMethod.Post, $"{Url}/{id}/confirm-medical")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(s.Doctor.WithoutMfa()).Send(HttpMethod.Post, $"{Url}/{id}/confirm-medical")).StatusCode);
        var list = await (await f.As(s.Doctor).GetAsync(Url)).Body();
        Assert.All(list.EnumerateArray(), x => Assert.Equal("AwaitingMedicalConfirmation", x.GetProperty("status").GetString()));
        Assert.Contains(list.EnumerateArray(), x => x.GetProperty("id").GetGuid() == id);

        var done = await f.As(s.Doctor).Send(HttpMethod.Post, $"{Url}/{id}/confirm-medical");
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
        var d = await done.Body();
        Assert.Equal("Completed", d.GetProperty("status").GetString());
        Assert.Equal(s.Doctor.Id, d.GetProperty("medicalConfirmedBy").GetGuid());

        var archive = await ArchiveAsync(d);
        Assert.Contains("ДІАГНОЗ-ЕКСПОРТ-777", JsonDocument.Parse(archive).RootElement.GetProperty("sections").GetProperty("medical").GetRawText().Replace("\\u", "\\u"), StringComparison.Ordinal);
        Assert.Contains("Персональний", archive);
        Assert.Contains("passportNo", archive);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(s.Doctor).Send(HttpMethod.Post, $"{Url}/{id}/confirm-medical")).StatusCode);
        var asAdmin = await (await f.As(Admin).GetAsync($"{Url}/{id}")).Body();
        Assert.NotEqual(JsonValueKind.Null, asAdmin.GetProperty("downloadUrl").ValueKind);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(s.Doctor).GetAsync($"{Url}/{id}")).StatusCode);
        Assert.NotEmpty(await f.QueryAsync($"select 1 from audit.access_log where resource_type = 'DataSubjectArchive' and resource_id = '{id}'"));
    }

    /// <summary>Експорт вболівальника збирає розділи Ticketing та Identity через внутрішні API; медичного підтвердження не потрібно.</summary>
    [Fact]
    public async Task Fan_export_collects_ticketing_and_identity_sections()
    {
        var fan = Guid.NewGuid(); f.Remote.Fans[fan] = "fan-export@example.com";
        var r = await f.As(Admin).Send(HttpMethod.Post, Url, new { subjectType = "Fan", subjectId = fan, kind = "Export" });
        Assert.True(r.StatusCode == HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        var d = await r.Body();
        Assert.Equal("Completed", d.GetProperty("status").GetString());
        var archive = await ArchiveAsync(d);
        Assert.Contains("fan-export@example.com", archive);
        var sections = JsonDocument.Parse(archive).RootElement.GetProperty("sections");
        Assert.True(sections.TryGetProperty("ticketing", out _) && sections.TryGetProperty("identity", out _));
        Assert.False(sections.TryGetProperty("medical", out _));
    }

    /// <summary>Анонімізація гравця: персональні поля замінено, статус Anonymized і запис «Anonymized» у журналі змін; агрегати (кількість гравців, навантаження) збережено; медичні записи лишаються прив'язаними до псевдоніма.</summary>
    [Fact]
    public async Task Player_anonymization_replaces_personal_fields_and_keeps_aggregates()
    {
        var s = await NewPlayerWithMedicalAsync();
        var before = (await f.QueryAsync($"select count(*) from team.players where team_id = '{s.TeamId}'"))[0];
        var casesBefore = (await f.QueryAsync($"select count(*) from medical.medical_cases where player_id = '{s.PlayerId}'"))[0];
        var r = await f.As(Admin).Send(HttpMethod.Post, Url, new { subjectType = "Player", subjectId = s.PlayerId, kind = "Anonymize", reason = "Вимога суб'єкта" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("Completed", (await r.Body()).GetProperty("status").GetString());

        var row = await f.QueryAsync($"select first_name || '|' || last_name || '|' || coalesce(passport_no,'-') || '|' || coalesce(guardian_contact,'-') || '|' || status || '|' || birth_date from team.players where id = '{s.PlayerId}'");
        var parts = row[0].Split('|');
        Assert.Equal("Анонімізовано", parts[0]);
        Assert.StartsWith("anon-", parts[1]);
        Assert.Equal(["-", "-", "Anonymized"], parts[2..5]);
        Assert.StartsWith("1999-01-01", parts[5]);
        Assert.Equal(before, (await f.QueryAsync($"select count(*) from team.players where team_id = '{s.TeamId}'"))[0]);
        Assert.Equal(casesBefore, (await f.QueryAsync($"select count(*) from medical.medical_cases where player_id = '{s.PlayerId}'"))[0]);
        Assert.NotEmpty(await f.QueryAsync($"select 1 from audit.change_log where entity_id = '{s.PlayerId}' and action = 'Anonymized'"));
        Assert.DoesNotContain("Персональний", string.Join("", await f.QueryAsync($"select changes::text from audit.change_log where entity_id = '{s.PlayerId}' and action = 'Anonymized'")));

        Assert.Equal(HttpStatusCode.Created, (await f.As(Admin).Send(HttpMethod.Post, Url, new { subjectType = "Player", subjectId = s.PlayerId, kind = "Anonymize" })).StatusCode);
    }

    /// <summary>Анонімізація працівника каскадом у Identity; анонімізація вболівальника — у Ticketing та Identity.</summary>
    [Fact]
    public async Task Staff_and_fan_anonymization_cascade_to_other_services()
    {
        var userId = Guid.NewGuid();
        var st = await f.As(Admin).Send(HttpMethod.Post, "/api/v1/staff", new { userId, firstName = "Працівник", lastName = "Тестовий", position = "Тренер", department = "Coaching", teamIds = Array.Empty<Guid>() });
        Assert.Equal(HttpStatusCode.Created, st.StatusCode);
        var staffId = (await st.Body()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Created, (await f.As(Admin).Send(HttpMethod.Post, Url, new { subjectType = "Staff", subjectId = staffId, kind = "Anonymize" })).StatusCode);
        Assert.Contains(f.Remote.Anonymized, a => a is { Service: "identity" } && a.Id == userId);
        var name = (await f.QueryAsync($"select last_name || '|' || coalesce(user_id::text,'-') from team.staff_members where id = '{staffId}'"))[0];
        Assert.StartsWith("anon-", name);
        Assert.EndsWith("|-", name);
        Assert.NotEmpty(await f.QueryAsync($"select 1 from audit.change_log where entity_id = '{staffId}' and action = 'Anonymized'"));

        var fan = Guid.NewGuid(); f.Remote.Fans[fan] = "fan-anon@example.com";
        Assert.Equal(HttpStatusCode.Created, (await f.As(Admin).Send(HttpMethod.Post, Url, new { subjectType = "Fan", subjectId = fan, kind = "Anonymize" })).StatusCode);
        Assert.Contains(f.Remote.Anonymized, a => a is { Service: "ticketing" } && a.Id == fan);
        Assert.Contains(f.Remote.Anonymized, a => a is { Service: "identity" } && a.Id == fan);
        Assert.EndsWith("@anonymized.invalid", f.Remote.Fans[fan]);
    }

    /// <summary>Завдання строків зберігання: гравець із контрактом, завершеним понад 5 років тому, і неактивний вболівальник анонімізуються; чинні суб'єкти — ні.</summary>
    [Fact]
    public async Task Retention_job_anonymizes_expired_subjects_only()
    {
        async Task<Guid> PlayerWithContract(string end)
        {
            var s = await NewPlayerWithMedicalAsync();
            var c = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/contracts", new { partyType = "Player", partyId = s.PlayerId, contractType = "Professional", startDate = "2015-01-01", endDate = end, salary = 1000, currency = "EUR" });
            Assert.Equal(HttpStatusCode.Created, c.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/contracts/{(await c.Body()).GetProperty("id").GetGuid()}/activate")).StatusCode);
            return s.PlayerId;
        }
        var old = await PlayerWithContract(DateTime.UtcNow.AddYears(-6).ToString("yyyy-MM-dd"));
        var recent = await PlayerWithContract(DateTime.UtcNow.AddYears(-1).ToString("yyyy-MM-dd"));
        var fan = Guid.NewGuid(); f.Remote.Fans[fan] = "inactive@example.com"; f.Remote.Inactive.Add(fan);

        var run = await f.As(Admin).Send(HttpMethod.Post, $"{Url}/retention/run");
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        Assert.Equal("Anonymized", (await f.QueryAsync($"select status from team.players where id = '{old}'"))[0]);
        Assert.NotEqual("Anonymized", (await f.QueryAsync($"select status from team.players where id = '{recent}'"))[0]);
        Assert.EndsWith("@anonymized.invalid", f.Remote.Fans[fan]);
        Assert.Equal("Retention", (await f.QueryAsync($"select source from privacy.data_subject_requests where subject_id = '{old}'"))[0]);
        Assert.Equal("1", (await f.QueryAsync($"select count(*) from medical.medical_cases where player_id = '{old}'"))[0]);
        await f.As(Admin).Send(HttpMethod.Post, $"{Url}/retention/run");
        Assert.Equal("1", (await f.QueryAsync($"select count(*) from privacy.data_subject_requests where subject_id = '{old}' and kind = 'Anonymize'"))[0]);
    }

    /// <summary>Створювати запити може лише Admin з MFA; невідомий суб'єкт — 404.</summary>
    [Fact]
    public async Task Only_admin_with_mfa_creates_requests()
    {
        var body = new { subjectType = "Fan", subjectId = Guid.NewGuid(), kind = "Export" };
        foreach (var role in new[] { "Medical", "Legal", "HR", "Finance", "Fan", "Executive" })
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With(role)).Send(HttpMethod.Post, Url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Admin.WithoutMfa()).Send(HttpMethod.Post, Url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(Admin).Send(HttpMethod.Post, Url, body)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).Send(HttpMethod.Post, Url, body)).StatusCode);
    }
}
