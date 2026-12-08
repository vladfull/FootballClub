using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Контракти (шифрування сум, матриця ролей), версії документів, порівняння, спливаючі контракти.</summary>
[Collection(CoreCollection.Name)]
public class ContractsApiTests(CoreFactory f)
{
    private static readonly TestUser Legal = TestUser.With("Legal");
    private static readonly string[] AllRoles =
        ["Admin", "Coach", "Medical", "SportsScience", "Scout", "SportingDirector", "Legal", "HR", "TicketManager", "Marketing", "Finance", "Executive", "Player", "Fan"];

    private static TestUser U(string role) => TestUser.With(role) with { Mfa = true };

    private async Task<Guid> PlayerAsync()
    {
        var r = await f.As(TestUser.With("SportingDirector")).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Контрактний", lastName = "Гравець" + Guid.NewGuid().ToString("N")[..6], birthDate = "2000-01-01", nationalities = new[] { "UA" }, positions = new[] { "CM" },
            teamId = (Guid?)null,
        });
        if (r.StatusCode != HttpStatusCode.Created) return Guid.NewGuid();
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> NewContractAsync(string start = "2026-01-01", string? end = null, decimal salary = 123456.78m, bool activate = true, string bonus = "Секретні бонуси")
    {
        var pid = Guid.NewGuid();
        var r = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/contracts", new
        {
            partyType = "Staff", partyId = pid, contractType = "Staff", startDate = start, endDate = end ?? DateTime.UtcNow.AddYears(2).ToString("yyyy-MM-dd"), salary, currency = "EUR", bonusTerms = bonus,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var id = (await r.Body()).GetProperty("id").GetGuid();
        if (activate) Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/contracts/{id}/activate")).StatusCode);
        return id;
    }

    private static MultipartFormDataContent File(string name, string text, string type = "text/plain", string? note = null)
    {
        var c = new MultipartFormDataContent();
        var part = new ByteArrayContent(Encoding.UTF8.GetBytes(text)); part.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
        c.Add(part, "file", name);
        if (note is not null) c.Add(new StringContent(note), "note");
        return c;
    }

    /// <summary>Матриця 2.2: читають SD/Legal/HR/Finance/Executive (з MFA), пишуть лише Legal; без MFA — 403.</summary>
    [Fact]
    public async Task Role_matrix()
    {
        var id = await NewContractAsync();
        string[] read = ["SportingDirector", "Legal", "HR", "Finance", "Executive"];
        foreach (var role in AllRoles)
        {
            var u = U(role);
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync("/api/v1/contracts")).StatusCode);
            Assert.Equal(read.Contains(role) ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await f.As(u).GetAsync($"/api/v1/contracts/{id}")).StatusCode);
            var w = await f.As(u).Send(HttpMethod.Post, "/api/v1/contracts", new { partyType = "Staff", partyId = Guid.NewGuid(), contractType = "Staff", startDate = "2026-01-01", endDate = "2028-01-01", salary = 1 });
            Assert.Equal(role == "Legal" ? HttpStatusCode.Created : HttpStatusCode.Forbidden, w.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Legal.WithoutMfa()).GetAsync("/api/v1/contracts")).StatusCode);
    }

    /// <summary>Executive не бачить сум (лише агрегати), Finance/Legal/HR/SD — бачать.</summary>
    [Fact]
    public async Task Executive_sees_no_amounts_but_summary()
    {
        var id = await NewContractAsync(salary: 777000);
        var exec = await (await f.As(U("Executive")).GetAsync($"/api/v1/contracts/{id}")).Body();
        Assert.Equal(System.Text.Json.JsonValueKind.Null, exec.GetProperty("salary").ValueKind);
        Assert.Equal(System.Text.Json.JsonValueKind.Null, exec.GetProperty("bonusTerms").ValueKind);
        var fin = await (await f.As(U("Finance")).GetAsync($"/api/v1/contracts/{id}")).Body();
        Assert.Equal(777000m, fin.GetProperty("salary").GetDecimal());
        Assert.Equal("Секретні бонуси", fin.GetProperty("bonusTerms").GetString());
        var sum = await f.As(U("Executive")).GetAsync("/api/v1/contracts/summary");
        Assert.Equal(HttpStatusCode.OK, sum.StatusCode);
        Assert.True((await sum.Body()).GetProperty("active").GetInt32() >= 1);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(U("Executive")).GetAsync($"/api/v1/contracts/{id}/documents")).StatusCode);
    }

    /// <summary>Зарплата й бонуси в БД — шифротекст; журнал змін маскує значення; читання пишеться в access_log.</summary>
    [Fact]
    public async Task Salary_and_bonus_are_encrypted_in_db_and_masked_in_audit()
    {
        var id = await NewContractAsync(salary: 424242.42m, bonus: "ТАЄМНИЙ-БОНУС-XYZ");
        await f.As(U("Finance")).GetAsync($"/api/v1/contracts/{id}");
        var salary = (await f.QueryAsync($"select salary from contracts.contracts where id = '{id}'"))[0];
        var bonus = (await f.QueryAsync($"select bonus_terms from contracts.contracts where id = '{id}'"))[0];
        Assert.DoesNotContain("424242", salary); Assert.DoesNotContain("ТАЄМНИЙ", bonus);
        Assert.NotEmpty(salary); Assert.NotEmpty(bonus);
        var audit = string.Concat(await f.QueryAsync($"select changes::text from audit.change_log where entity_id = '{id}'"));
        Assert.DoesNotContain("424242", audit); Assert.DoesNotContain("ТАЄМНИЙ", audit);
        Assert.NotEqual("0", (await f.QueryAsync($"select count(*) from audit.access_log where resource_type = 'Contract' and resource_id = '{id}'"))[0]);
    }

    /// <summary>Валідація й стани контракту.</summary>
    [Fact]
    public async Task Validation_and_transitions()
    {
        var bad = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/contracts", new { partyType = "Staff", partyId = Guid.NewGuid(), contractType = "Staff", startDate = "2026-05-01", endDate = "2026-01-01", salary = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        var missing = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/contracts", new { partyType = "Player", partyId = Guid.NewGuid(), contractType = "Professional", startDate = "2026-01-01", endDate = "2028-01-01", salary = 1 });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        var id = await NewContractAsync(activate: false);
        Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/contracts/{id}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/contracts/{id}/activate")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/contracts/{id}/terminate")).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/contracts/{id}/terminate")).StatusCode);
    }

    /// <summary>Конфлікт версій (xmin) при зміні.</summary>
    [Fact]
    public async Task Update_uses_optimistic_concurrency()
    {
        var id = await NewContractAsync(activate: false);
        var c = await (await f.As(Legal).GetAsync($"/api/v1/contracts/{id}")).Body();
        var ver = c.GetProperty("version").GetUInt32();
        object Body(uint v, decimal s) => new { partyType = "Staff", partyId = c.GetProperty("partyId").GetGuid(), contractType = "Staff", startDate = "2026-01-01", endDate = "2029-01-01", salary = s, version = v };
        Assert.Equal(HttpStatusCode.OK, (await f.As(Legal).Send(HttpMethod.Put, $"/api/v1/contracts/{id}", Body(ver, 10))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await f.As(Legal).Send(HttpMethod.Put, $"/api/v1/contracts/{id}", Body(ver, 20))).StatusCode);
    }

    /// <summary>Версії документів нумеруються, порівнюються (diff), завантажуються підписаним посиланням; append-only на рівні БД.</summary>
    [Fact]
    public async Task Document_versions_compare_download_and_append_only()
    {
        var id = await NewContractAsync();
        var v1 = await f.As(Legal).PostAsync($"/api/v1/contracts/{id}/documents", File("c.txt", "рядок 1\nрядок 2\nрядок 3", note: "первинна"));
        Assert.Equal(HttpStatusCode.Created, v1.StatusCode);
        Assert.Equal(1, (await v1.Body()).GetProperty("version").GetInt32());
        var v2 = await f.As(Legal).PostAsync($"/api/v1/contracts/{id}/documents", File("c.txt", "рядок 1\nрядок 2 змінено\nрядок 3"));
        Assert.Equal(2, (await v2.Body()).GetProperty("version").GetInt32());
        var v3 = await f.As(Legal).PostAsync($"/api/v1/contracts/{id}/documents", File("c.txt", "рядок 1\nрядок 2 змінено\nрядок 3"));
        Assert.Equal(3, (await v3.Body()).GetProperty("version").GetInt32());

        var list = await (await f.As(U("HR")).GetAsync($"/api/v1/contracts/{id}/documents")).Body();
        Assert.Equal(3, list.GetArrayLength());
        Assert.Equal(3, list[0].GetProperty("version").GetInt32());

        var cmp = await (await f.As(U("Finance")).GetAsync($"/api/v1/contracts/{id}/documents/compare?from=1&to=2")).Body();
        Assert.False(cmp.GetProperty("identical").GetBoolean());
        var diff = cmp.GetProperty("textDiff").EnumerateArray().Select(x => x.GetString()).ToList();
        Assert.Contains("- рядок 2", diff); Assert.Contains("+ рядок 2 змінено", diff);
        Assert.True((await (await f.As(U("Finance")).GetAsync($"/api/v1/contracts/{id}/documents/compare?from=2&to=3")).Body()).GetProperty("identical").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(U("Finance")).GetAsync($"/api/v1/contracts/{id}/documents/compare?from=1&to=9")).StatusCode);

        var dl = await (await f.As(U("SportingDirector")).GetAsync($"/api/v1/contracts/{id}/documents/1/download")).Body();
        Assert.False(string.IsNullOrEmpty(dl.GetProperty("url").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(U("Finance")).GetAsync($"/api/v1/contracts/{id}/documents/9/download")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(U("Finance")).PostAsync($"/api/v1/contracts/{id}/documents", File("x.txt", "x"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Legal).PostAsync($"/api/v1/contracts/{id}/documents", new MultipartFormDataContent())).StatusCode);

        Assert.Equal("False", (await f.QueryAsync("select has_table_privilege('core_contracts','contracts.contract_documents','UPDATE')"))[0]);
        Assert.Equal("False", (await f.QueryAsync("select has_table_privilege('core_contracts','contracts.contract_documents','DELETE')"))[0]);
        Assert.Equal("True", (await f.QueryAsync("select has_table_privilege('core_contracts','contracts.contract_documents','INSERT')"))[0]);
    }

    /// <summary>Спливаючі контракти: лише чинні в межах withinDays.</summary>
    [Fact]
    public async Task Expiring_lists_active_contracts_within_window()
    {
        var soon = await NewContractAsync(end: DateTime.UtcNow.AddDays(20).ToString("yyyy-MM-dd"));
        var later = await NewContractAsync(end: DateTime.UtcNow.AddDays(400).ToString("yyyy-MM-dd"));
        var draft = await NewContractAsync(end: DateTime.UtcNow.AddDays(10).ToString("yyyy-MM-dd"), activate: false);
        var ids = (await (await f.As(U("HR")).GetAsync("/api/v1/contracts/expiring?withinDays=30")).Body()).EnumerateArray().Select(x => x.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(soon, ids); Assert.DoesNotContain(later, ids); Assert.DoesNotContain(draft, ids);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(U("HR")).GetAsync("/api/v1/contracts/expiring?withinDays=0")).StatusCode);
    }
}
