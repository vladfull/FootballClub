using System.Net;
using System.Text.Json;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Внутрішні API експорту й анонімізації вболівальників для Core; недоступні звичайним користувачам.</summary>
[Collection(TicketingCollection.Name)]
public class PrivacyTests(TicketingFactory f)
{
    private const string Api = "/api/v1/ticketing";

    private HttpClient Service()
    {
        var c = f.CreateClient();
        c.DefaultRequestHeaders.Add("X-Test-User", Guid.NewGuid().ToString());
        c.DefaultRequestHeaders.Add("X-Test-Scope", "privacy.internal");
        return c;
    }

    /// <summary>Експорт містить профіль, замовлення й квитки; анонімізація стирає email, ім'я, телефон і згоду, а замовлення та квитки (агрегати) лишає.</summary>
    [Fact]
    public async Task Fan_export_and_anonymization_keep_orders_but_drop_personal_data()
    {
        var sc = await Scenario.CreateAsync(f);
        var fan = Scenario.NewFan();
        await sc.BuyAsync(fan, sc.Seats[0]);
        await f.As(fan).Send(HttpMethod.Patch, $"{Api}/me/profile", new { language = "en", phone = "+380509998877", marketingConsent = true });
        var svc = Service();

        var export = await (await svc.GetAsync($"/internal/v1/privacy/subjects/{fan.Id}/export")).Body();
        Assert.Equal("+380509998877", export.GetProperty("profile").GetProperty("phone").GetString());
        Assert.Equal(1, export.GetProperty("orders").GetArrayLength());
        Assert.Equal(1, export.GetProperty("tickets").GetArrayLength());

        var orders = (await f.QueryAsync($"select count(*) from orders where fan_id='{fan.Id}'"))[0];
        var an = await svc.Send(HttpMethod.Post, $"/internal/v1/privacy/subjects/{fan.Id}/anonymize", new { pseudonym = "anon-0123456789" });
        Assert.Equal(HttpStatusCode.OK, an.StatusCode);
        var row = (await f.QueryAsync($"select coalesce(email,'-')||'|'||coalesce(display_name,'-')||'|'||coalesce(phone,'-')||'|'||marketing_consent from fans where id='{fan.Id}'"))[0];
        Assert.Equal("anon-0123456789@anonymized.invalid|anon-0123456789|-|false", row);
        Assert.Equal(orders, (await f.QueryAsync($"select count(*) from orders where fan_id='{fan.Id}'"))[0]);
        Assert.Equal(0, (await (await svc.Send(HttpMethod.Post, $"/internal/v1/privacy/subjects/{fan.Id}/anonymize", new { pseudonym = "anon-0123456789" })).Body()).GetProperty("changed").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await svc.GetAsync($"/internal/v1/privacy/subjects/{Guid.NewGuid()}/export")).StatusCode);
    }

    /// <summary>Неактивні вболівальники: без замовлень і балів після межі; з активністю — не повертаються.</summary>
    [Fact]
    public async Task Inactive_fans_exclude_recently_active()
    {
        var sc = await Scenario.CreateAsync(f);
        var active = Scenario.NewFan(); await sc.BuyAsync(active, sc.Seats[1]);
        var idle = Scenario.NewFan(); await f.As(idle).Send(HttpMethod.Get, $"{Api}/me/profile");
        await f.QueryAsync($"update fans set created_at = now() - interval '4 years' where id='{idle.Id}' returning 1");
        var ids = JsonSerializer.Deserialize<List<Guid>>(await (await Service().GetAsync($"/internal/v1/privacy/inactive-fans?before={Uri.EscapeDataString(DateTimeOffset.UtcNow.AddYears(-3).ToString("O"))}")).Content.ReadAsStringAsync())!;
        Assert.Contains(idle.Id, ids);
        Assert.DoesNotContain(active.Id, ids);
    }

    /// <summary>Звичайний користувач, турнікет і анонім доступу до внутрішніх ендпоїнтів не мають.</summary>
    [Fact]
    public async Task Internal_endpoints_are_closed_to_everyone_but_service_scope()
    {
        var fan = Scenario.NewFan();
        var url = $"/internal/v1/privacy/subjects/{fan.Id}/export";
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(fan).GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.Gates().GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).GetAsync(url)).StatusCode);
    }
}
