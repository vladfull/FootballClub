using System.Diagnostics;
using System.Net;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using FootballClub.Ticketing.Sales;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Сканування на вході та моніторинг продажу.</summary>
[Collection(TicketingCollection.Name)]
public class EntryTests(TicketingFactory f)
{
    private const string Api = "/api/v1/ticketing";

    private Task<HttpResponseMessage> Scan(string token, string gate = "G1") => f.Gates().Send(HttpMethod.Post, $"{Api}/entry/scan", new { qrToken = token, gate });

    private async Task<string> TokenAsync(Guid orderId) => (await f.QueryAsync($"select qr_token from tickets where order_id='{orderId}' order by created_at limit 1"))[0];

    /// <summary>Accepted → Duplicate; невідомий і повернений квитки — Invalid; у події немає даних вболівальника.</summary>
    [Fact]
    public async Task Scan_results_accepted_duplicate_invalid_and_event_has_no_fan_data()
    {
        var sc = await Scenario.CreateAsync(f);
        var fan = Scenario.NewFan();
        var order = await sc.BuyAsync(fan, sc.Seats[0], sc.Seats[1]);
        var token = await TokenAsync(order);
        var first = await (await Scan(token)).Body();
        Assert.Equal("Accepted", first.GetProperty("result").GetString());
        Assert.Equal("A", first.GetProperty("sector").GetString());
        Assert.Equal("Duplicate", (await (await Scan(token, "G2")).Body()).GetProperty("result").GetString());
        var unknown = await (await Scan("nope-nope-nope")).Body();
        Assert.Equal("Invalid", unknown.GetProperty("result").GetString());
        Assert.Equal("unknown_token", unknown.GetProperty("reason").GetString());
        Assert.Equal("Used", (await f.QueryAsync($"select status from tickets where qr_token='{token}'"))[0]);

        var payload = (await f.QueryAsync($"select payload::text from messaging.outbox_messages where type='ticketing.entry.scanned' and payload->>'matchId'='{sc.MatchId}'")).Single();
        Assert.DoesNotContain(fan.Id.ToString(), payload);
        Assert.DoesNotContain("fan", payload, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"sectorCode\": \"A\"", payload);
        Assert.Equal("2", (await f.QueryAsync($"select count(*) from entry_scans where sale_event_id='{sc.EventId}'"))[0]);

        var second = (await f.QueryAsync($"select qr_token from tickets where order_id='{order}' and status='Active'")).Single();
        var id = (await f.QueryAsync($"select id from tickets where qr_token='{second}'"))[0];
        await f.As(fan).Send(HttpMethod.Post, $"{Api}/me/tickets/{id}/decision", new { decision = "refund" });
        await f.QueryAsync($"update tickets set status='Refunded' where qr_token='{second}' returning 1");
        var refunded = await (await Scan(second)).Body();
        Assert.Equal("Invalid", refunded.GetProperty("result").GetString());
        Assert.Equal("not_active", refunded.GetProperty("reason").GetString());
    }

    /// <summary>Паралельні скани одного квитка: рівно один Accepted; скан ≤ 300 мс (p95); перенесений матч — Invalid.</summary>
    [Fact]
    public async Task Parallel_scans_give_single_accept_fast_and_postponed_match_is_invalid()
    {
        var sc = await Scenario.CreateAsync(f);
        var order = await sc.BuyAsync(Scenario.NewFan(), sc.Seats[0], sc.Seats[1], sc.Seats[2]);
        var tokens = await f.QueryAsync($"select qr_token from tickets where order_id='{order}' order by created_at");
        var res = await Task.WhenAll(Enumerable.Range(0, 40).Select(_ => Task.Run(async () => (await (await Scan(tokens[0])).Body()).GetProperty("result").GetString())));
        Assert.Equal(1, res.Count(r => r == "Accepted"));
        Assert.Equal(39, res.Count(r => r == "Duplicate"));

        var times = new List<double>();
        await Scan(tokens[1]);
        for (var i = 0; i < 60; i++)
        {
            var sw = Stopwatch.StartNew();
            var r = await Scan(i % 2 == 0 ? tokens[1] : "x" + i);
            sw.Stop(); Assert.Equal(HttpStatusCode.OK, r.StatusCode); times.Add(sw.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        Assert.True(times[(int)(times.Count * 0.95)] <= 300, $"p95 = {times[(int)(times.Count * 0.95)]:0} мс");

        await f.WithService<FootballClub.Ticketing.Venue.MatchPostponedHandler>(h => h.HandleAsync(new MatchPostponed(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), sc.MatchId, "x", null), default));
        var inv = await (await Scan(tokens[2])).Body();
        Assert.Equal("Invalid", inv.GetProperty("result").GetString());
    }

    /// <summary>Авторизація: лише токен клієнта gates зі scope ticketing.entry; валідація тіла.</summary>
    [Fact]
    public async Task Scan_requires_gates_client_scope()
    {
        var body = new { qrToken = "abc", gate = "G1" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).Send(HttpMethod.Post, $"{Api}/entry/scan", body)).StatusCode);
        foreach (var role in new[] { "Fan", "TicketManager", "Admin" })
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With(role)).Send(HttpMethod.Post, $"{Api}/entry/scan", body)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Gates().Send(HttpMethod.Post, $"{Api}/entry/scan", new { qrToken = "", gate = "G1" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.Gates().Send(HttpMethod.Post, $"{Api}/entry/scan", new { qrToken = "abc" })).StatusCode);
    }

    /// <summary>Моніторинг: продано за секторами, заповнення відносно ліміту, надходження, скани; список вболівальників; ролі.</summary>
    [Fact]
    public async Task Stats_and_fans_list_for_ticket_manager()
    {
        var sc = await Scenario.CreateAsync(f);
        var fan = Scenario.NewFan();
        var order = await sc.BuyAsync(fan, sc.Seats[0], sc.Seats[30]);
        await Scan(await TokenAsync(order));
        var mgr = TestUser.With("TicketManager");
        var s = await (await f.As(mgr).GetAsync($"{Api}/sale-events/{sc.EventId}/stats")).Body();
        Assert.Equal(2, s.GetProperty("sold").GetInt32());
        Assert.Equal(600m, s.GetProperty("revenue").GetDecimal());
        Assert.Equal(1, s.GetProperty("scanned").GetInt32());
        Assert.Equal(Math.Round(100.0 * 2 / 60, 1), s.GetProperty("fillPercent").GetDouble(), 1);
        Assert.Equal(2, s.GetProperty("sectors").EnumerateArray().Count(x => x.GetProperty("sold").GetInt32() == 1));
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Fan")).GetAsync($"{Api}/sale-events/{sc.EventId}/stats")).StatusCode);
        var fans = await (await f.As(mgr).GetAsync($"{Api}/fans?q={fan.Id:N}")).Body();
        Assert.Equal(1, fans.GetProperty("total").GetInt32());
        Assert.Equal(2, fans.GetProperty("items")[0].GetProperty("tickets").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Marketing")).GetAsync($"{Api}/fans")).StatusCode);
    }
}
