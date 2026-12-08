using System.Net;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using FootballClub.Ticketing.Loyalty;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Правила нарахування балів (unit).</summary>
public class LoyaltyRulesTests
{
    /// <summary>1 бал за кожні 10 грн, округлення вниз, нульова/від'ємна сума — 0.</summary>
    [Theory]
    [InlineData(600, 10, 60)]
    [InlineData(599.99, 10, 59)]
    [InlineData(9, 10, 0)]
    [InlineData(0, 10, 0)]
    [InlineData(-5, 10, 0)]
    [InlineData(100, 0, 0)]
    public void Purchase_points(double amount, int uah, int expected) => Assert.Equal(expected, LoyaltyRules.PurchasePoints((decimal)amount, uah));

    /// <summary>Межі рівнів 200/1000.</summary>
    [Theory]
    [InlineData(0, "Member")]
    [InlineData(199, "Member")]
    [InlineData(200, "Silver")]
    [InlineData(999, "Silver")]
    [InlineData(1000, "Gold")]
    public void Tier_thresholds(int earned, string tier) => Assert.Equal(tier, LoyaltyRules.TierFor(earned, 200, 1000));
}

/// <summary>Членство, бали за покупки й відвідування, пріоритет у черзі.</summary>
[Collection(TicketingCollection.Name)]
public class LoyaltyTests(TicketingFactory f)
{
    private const string Api = "/api/v1/ticketing";
    private static readonly TestUser Manager = TestUser.With("TicketManager");

    /// <summary>Не член бали не отримує; член — 1 бал за 10 грн; квиток на вході дає 10 балів один раз; рівень і історія в кабінеті.</summary>
    [Fact]
    public async Task Members_earn_points_for_purchase_and_attendance_once()
    {
        var sc = await Scenario.CreateAsync(f);
        var outsider = Scenario.NewFan();
        await sc.BuyAsync(outsider, sc.Seats[5]);
        Assert.Equal(0, (await (await f.As(outsider).Send(HttpMethod.Get, $"{Api}/me/membership")).Body()).GetProperty("balance").GetInt32());

        var fan = Scenario.NewFan();
        var joined = await (await f.As(fan).Send(HttpMethod.Post, $"{Api}/me/membership")).Body();
        Assert.True(joined.GetProperty("isMember").GetBoolean());
        Assert.Equal("Member", joined.GetProperty("tier").GetString());
        var order = await sc.BuyAsync(fan, sc.Seats[0], sc.Seats[1]);
        var total = decimal.Parse((await f.QueryAsync($"select total_amount from orders where id='{order}'"))[0]);
        var expected = (int)(total / 10);
        Assert.True(expected > 0);

        var token = (await f.QueryAsync($"select qr_token from tickets where order_id='{order}' order by created_at limit 1"))[0];
        Assert.Equal(HttpStatusCode.OK, (await f.Gates().Send(HttpMethod.Post, $"{Api}/entry/scan", new { qrToken = token, gate = "G1" })).StatusCode);
        await f.Gates().Send(HttpMethod.Post, $"{Api}/entry/scan", new { qrToken = token, gate = "G2" });

        var loyalty = await (await f.As(fan).Send(HttpMethod.Get, $"{Api}/me/loyalty")).Body();
        Assert.Equal(expected + 10, loyalty.GetProperty("state").GetProperty("balance").GetInt32());
        Assert.Equal(2, loyalty.GetProperty("items").GetArrayLength());

        await f.WithService<LoyaltyService>(s => s.OnOrderPaidAsync(fan.Id, order, total));
        var again = await (await f.As(fan).Send(HttpMethod.Get, $"{Api}/me/membership")).Body();
        Assert.Equal(expected + 10, again.GetProperty("balance").GetInt32());
    }

    /// <summary>Списання не дає піти в мінус; коригування вимагає причину; зміна правил діє одразу; рівень зростає.</summary>
    [Fact]
    public async Task Redeem_adjust_rules_and_tiers()
    {
        var fan = Scenario.NewFan();
        var c = f.As(fan);
        await c.Send(HttpMethod.Post, $"{Api}/me/membership");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Send(HttpMethod.Post, $"{Api}/me/loyalty/redeem", new { points = 5 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await c.Send(HttpMethod.Put, $"{Api}/loyalty/rules", new { silverFrom = 1 })).StatusCode);
        await c.Send(HttpMethod.Get, $"{Api}/me/profile");

        var m = f.As(Manager);
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Send(HttpMethod.Post, $"{Api}/fans/{fan.Id}/loyalty/adjust", new { points = 250 })).StatusCode);
        var adj = await (await m.Send(HttpMethod.Post, $"{Api}/fans/{fan.Id}/loyalty/adjust", new { points = 250, note = "Подарунок" })).Body();
        Assert.Equal("Silver", adj.GetProperty("tier").GetString());
        Assert.Equal(200, (await (await c.Send(HttpMethod.Post, $"{Api}/me/loyalty/redeem", new { points = 50 })).Body()).GetProperty("balance").GetInt32());
        Assert.Equal("Silver", (await (await c.Send(HttpMethod.Get, $"{Api}/me/membership")).Body()).GetProperty("tier").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await m.Send(HttpMethod.Put, $"{Api}/loyalty/rules", new { silverFrom = 100, goldFrom = 200 })).StatusCode);
        Assert.Equal("Gold", (await (await c.Send(HttpMethod.Get, $"{Api}/me/membership")).Body()).GetProperty("tier").GetString());
        await m.Send(HttpMethod.Put, $"{Api}/loyalty/rules", new { silverFrom = 200, goldFrom = 1000 });
        Assert.Equal(HttpStatusCode.BadRequest, (await m.Send(HttpMethod.Put, $"{Api}/loyalty/rules", new { silverFrom = 500, goldFrom = 100 })).StatusCode);

        var ev = await f.QueryAsync($"select payload::text from messaging.outbox_messages where type='ticketing.membership.changed' and payload->>'fanId'='{fan.Id}'");
        Assert.True(ev.Count >= 2);
        Assert.DoesNotContain("@", string.Concat(ev));
    }

    /// <summary>Член клубу входить у чергу за годину до загального продажу, звичайний вболівальник — ні.</summary>
    [Fact]
    public async Task Member_enters_queue_one_hour_before_general_sale()
    {
        var sc = await Scenario.CreateAsync(f);
        await f.QueryAsync($"update sale_events set opens_at = now() + interval '30 minutes' where id='{sc.EventId}' returning 1");
        var member = Scenario.NewFan(); var other = Scenario.NewFan();
        await f.As(member).Send(HttpMethod.Post, $"{Api}/me/membership");
        var r = await f.As(member).Send(HttpMethod.Post, $"{Api}/sale-events/{sc.EventId}/queue");
        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(other).Send(HttpMethod.Post, $"{Api}/sale-events/{sc.EventId}/queue")).StatusCode);
    }
}
