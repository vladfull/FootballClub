using System.Net;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using FootballClub.Ticketing.Sales;
using FootballClub.Ticketing.Venue;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Абонементи: продукт, купівля, автоматичне резервування місця на нові домашні матчі.</summary>
[Collection(TicketingCollection.Name)]
public class SeasonTicketTests(TicketingFactory f)
{
    private const string Api = "/api/v1/ticketing";
    private static readonly TestUser Manager = TestUser.With("TicketManager");

    private async Task<Guid> ProductAsync(int fromDays = 1, int toDays = 60, decimal price = 1500)
    {
        var r = await f.As(Manager).Send(HttpMethod.Post, $"{Api}/season-ticket-products", new
        {
            season = "2026/27", kind = "FullSeason", name = "Повний сезон", price, validFrom = DateTimeOffset.UtcNow.AddDays(fromDays), validTo = DateTimeOffset.UtcNow.AddDays(toDays),
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.Body()).GetProperty("id").GetGuid();
    }

    private async Task<Guid> NewMatchAsync(int inDays)
    {
        var id = Guid.NewGuid();
        await f.WithService<MatchScheduledHandler>(h => h.HandleAsync(new MatchScheduled(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), id, "Ліга", "Новий", DateTimeOffset.UtcNow.AddDays(inDays), "Home"), default));
        return await f.WithDb(db => db.SaleEvents.Where(e => e.MatchId == id).Select(e => e.Id).FirstAsync());
    }

    private async Task<HttpResponseMessage> BuyAsync(TestUser fan, Guid product, Guid seat, string? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/season-tickets") { Content = System.Net.Http.Json.JsonContent.Create(new { productId = product, seatId = seat }) };
        req.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await f.As(fan).SendAsync(req);
    }

    /// <summary>Купівля → оплата → місце автоматично резервується на наявні й нові домашні матчі в межах дії; поза межами — ні.</summary>
    [Fact]
    public async Task Season_ticket_reserves_fixed_seat_for_each_home_match_in_validity()
    {
        var sc = await Scenario.CreateAsync(f);
        var product = await ProductAsync(toDays: 30);
        var fan = Scenario.NewFan();
        var seat = sc.Seats[10];
        var buy = await BuyAsync(fan, product, seat);
        Assert.Equal(HttpStatusCode.Created, buy.StatusCode);
        var orderId = (await buy.Body()).GetProperty("orderId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await sc.PayAsync(orderId)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await sc.PayAsync(orderId)).StatusCode);

        var mine = (await (await f.As(fan).GetAsync($"{Api}/me/tickets")).Body()).EnumerateArray().ToList();
        Assert.Single(mine);
        Assert.Equal(0m, mine[0].GetProperty("price").GetDecimal());
        var inside = await NewMatchAsync(20);
        var outside = await NewMatchAsync(40);
        Assert.Equal("1", (await f.QueryAsync($"select count(*) from tickets where sale_event_id='{inside}' and seat_id='{seat}' and status='Active'"))[0]);
        Assert.Equal("0", (await f.QueryAsync($"select count(*) from tickets where sale_event_id='{outside}'"))[0]);
        Assert.Single(await f.QueryAsync($"select id from messaging.outbox_messages where type='ticketing.seasonticket.sold' and payload->>'productId'='{product}'"));
        Assert.Equal("Active", (await f.QueryAsync($"select status from season_tickets where order_id='{orderId}'"))[0]);

        await f.WithDb(async db => { await db.SaleEvents.Where(e => e.Id == inside).ExecuteUpdateAsync(u => u.SetProperty(e => e.Status, SaleEventStatus.Open)); return 0; });
        var other = Scenario.NewFan();
        var tok = (await (await f.As(other).Send(HttpMethod.Post, $"{Api}/sale-events/{inside}/queue")).Body()).GetProperty("queueToken").GetString();
        var adm = (await (await f.As(other).GetAsync($"{Api}/queue/{tok}")).Body()).GetProperty("admissionToken").GetString();
        var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/holds") { Content = System.Net.Http.Json.JsonContent.Create(new { saleEventId = inside, seatIds = new[] { seat } }) };
        req.Headers.Add("X-Admission-Token", adm);
        Assert.Equal(HttpStatusCode.Conflict, (await f.As(other).SendAsync(req)).StatusCode);

        var list = await (await f.As(fan).GetAsync($"{Api}/me/season-tickets")).Body();
        Assert.Equal("Active", list[0].GetProperty("status").GetString());
    }

    /// <summary>Місце не можна закріпити двічі в перетині періодів; неоплачений абонемент звільняє місце після спливання.</summary>
    [Fact]
    public async Task Seat_cannot_be_double_booked_and_unpaid_season_ticket_releases_it()
    {
        var sc = await Scenario.CreateAsync(f);
        var product = await ProductAsync(toDays: 90);
        var seat = sc.Seats[11];
        var a = Scenario.NewFan(); var b = Scenario.NewFan();
        var first = await BuyAsync(a, product, seat);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var second = await BuyAsync(b, product, seat);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("ticketing.season.seat_taken", (await second.Body()).GetProperty("code").GetString());
        var seat2 = sc.Seats[12];
        var res = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => BuyAsync(Scenario.NewFan(), product, seat2))));
        Assert.Equal(1, res.Count(r => r.StatusCode == HttpStatusCode.Created));
        var key = "season-" + Guid.NewGuid();
        var s1 = await BuyAsync(a, product, sc.Seats[13], key); var s2 = await BuyAsync(a, product, sc.Seats[13], key);
        Assert.Equal(HttpStatusCode.Created, s1.StatusCode); Assert.Equal(HttpStatusCode.OK, s2.StatusCode);
        var orderId = (await first.Body()).GetProperty("orderId").GetGuid();
        await f.QueryAsync($"update orders set expires_at = now() - interval '1 minute' where id='{orderId}' returning 1");
        await f.WithService<OrderService>(s => s.ExpireAsync(DateTimeOffset.UtcNow, default));
        Assert.Equal("Cancelled", (await f.QueryAsync($"select status from season_tickets where order_id='{orderId}'"))[0]);
        Assert.Equal(HttpStatusCode.Created, (await BuyAsync(b, product, seat)).StatusCode);
    }

    /// <summary>Продукти: каталог анонімно лише активні; CRUD — TicketManager; продану ціну змінювати не можна; валідація.</summary>
    [Fact]
    public async Task Products_catalog_crud_and_validation()
    {
        var id = await ProductAsync();
        Assert.Contains((await (await f.As(null).GetAsync($"{Api}/season-ticket-products")).Body()).EnumerateArray(), p => p.GetProperty("id").GetGuid() == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Scenario.NewFan()).Send(HttpMethod.Post, $"{Api}/season-ticket-products", new { season = "x" })).StatusCode);
        var bad = await f.As(Manager).Send(HttpMethod.Post, $"{Api}/season-ticket-products", new { season = "s", kind = "HalfSeason", price = -1, validFrom = DateTimeOffset.UtcNow, validTo = DateTimeOffset.UtcNow.AddDays(1) });
        Assert.Equal("ticketing.season.invalid_price", (await bad.Body()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await f.As(Manager).Send(HttpMethod.Patch, $"{Api}/season-ticket-products/{id}", new { isActive = false })).StatusCode);
        Assert.DoesNotContain((await (await f.As(null).GetAsync($"{Api}/season-ticket-products")).Body()).EnumerateArray(), p => p.GetProperty("id").GetGuid() == id);
        var sc = await Scenario.CreateAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await BuyAsync(Scenario.NewFan(), id, sc.Seats[0])).StatusCode);
        var live = await ProductAsync();
        var buy = await BuyAsync(Scenario.NewFan(), live, sc.Seats[1]);
        Assert.Equal(HttpStatusCode.Created, buy.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await f.As(Manager).Send(HttpMethod.Patch, $"{Api}/season-ticket-products/{live}", new { price = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await f.As(Manager).Send(HttpMethod.Delete, $"{Api}/season-ticket-products/{live}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await f.As(Manager).Send(HttpMethod.Delete, $"{Api}/season-ticket-products/{id}")).StatusCode);
    }
}
