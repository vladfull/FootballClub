using System.Net;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using FootballClub.Ticketing.Sales;
using FootballClub.Ticketing.Venue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Перенесення та скасування матчу.</summary>
[Collection(TicketingCollection.Name)]
public class PostponementTests(TicketingFactory f)
{
    private const string Api = "/api/v1/ticketing";

    private Task Postpone(Scenario sc, DateTimeOffset? newDate = null) =>
        f.WithService<MatchPostponedHandler>(h => h.HandleAsync(new MatchPostponed(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), sc.MatchId, "тривога", newDate), default));

    private Task Cancel(Scenario sc) =>
        f.WithService<MatchCancelledHandler>(h => h.HandleAsync(new MatchCancelled(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), sc.MatchId, "форс-мажор"), default));

    private Task<HttpResponseMessage> Decide(TestUser fan, Guid ticket, string decision) =>
        f.As(fan).Send(HttpMethod.Post, $"{Api}/me/tickets/{ticket}/decision", new { decision });

    private async Task<Guid> OnlyTicket(TestUser fan) =>
        (await (await f.As(fan).GetAsync($"{Api}/me/tickets")).Body()).EnumerateArray().Last().GetProperty("id").GetGuid();

    /// <summary>Перенесення: усі чинні квитки → PendingDecision, листи з посиланням; «залишити» → Active, «повернути» → повернення через адаптер.</summary>
    [Fact]
    public async Task Postponed_match_moves_tickets_to_pending_decision_and_fans_choose()
    {
        var sc = await Scenario.CreateAsync(f);
        var keeper = Scenario.NewFan(); var leaver = Scenario.NewFan(); var late = Scenario.NewFan();
        await sc.BuyAsync(keeper, sc.Seats[0]); await sc.BuyAsync(leaver, sc.Seats[1], sc.Seats[2]);
        var (_, unpaid) = await sc.BuyUpToPaymentAsync(late, sc.Seats[3]);
        await f.As(leaver).Send(HttpMethod.Patch, $"{Api}/me/profile", new { language = "en", phone = "+380501112233" });

        await Postpone(sc, DateTimeOffset.UtcNow.AddDays(30));
        Assert.Equal("Postponed", (await f.QueryAsync($"select status from sale_events where id='{sc.EventId}'"))[0]);
        Assert.Equal("3", (await f.QueryAsync($"select count(*) from tickets where sale_event_id='{sc.EventId}' and status='PendingDecision'"))[0]);
        await f.DrainNotificationsAsync();
        var mail = f.Emails.Sent.Single(m => m.To == $"{keeper.Id:N}@fans.test" && m.Subject.Contains("перенесено"));
        Assert.Contains("/tickets?decide=", mail.Body);
        Assert.Contains(f.Emails.Sent, m => m.To == $"{leaver.Id:N}@fans.test" && m.Subject.Contains("postponed"));
        var ticket = await OnlyTicket(keeper);
        var dto = (await (await f.As(keeper).GetAsync($"{Api}/me/tickets")).Body())[0];
        Assert.Equal("PendingDecision", dto.GetProperty("status").GetString());
        Assert.Equal("Postponed", dto.GetProperty("saleEventStatus").GetString());

        await sc.PayAsync(unpaid);
        Assert.Equal("Cancelled", (await f.QueryAsync($"select status from orders where id='{unpaid}'"))[0]);
        Assert.Equal("Done", (await f.QueryAsync($"select status from refunds where order_id='{unpaid}'"))[0]);

        Assert.Equal(HttpStatusCode.NotFound, (await Decide(Scenario.NewFan(), ticket, "keep")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Decide(keeper, ticket, "maybe")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await Decide(keeper, ticket, "keep")).StatusCode);
        Assert.Equal("Active", (await f.QueryAsync($"select status from tickets where id='{ticket}'"))[0]);
        var again = await Decide(keeper, ticket, "refund");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, again.StatusCode);

        var tickets = (await (await f.As(leaver).GetAsync($"{Api}/me/tickets")).Body()).EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).ToList();
        var orderId = (await f.QueryAsync($"select order_id from tickets where id='{tickets[0]}'"))[0];
        Assert.Equal(HttpStatusCode.NoContent, (await Decide(leaver, tickets[0], "refund")).StatusCode);
        Assert.Equal("PartiallyRefunded", (await f.QueryAsync($"select status from orders where id='{orderId}'"))[0]);
        Assert.Equal(HttpStatusCode.NoContent, (await Decide(leaver, tickets[1], "refund")).StatusCode);
        Assert.Equal("Refunded", (await f.QueryAsync($"select status from orders where id='{orderId}'"))[0]);
        Assert.Equal(2, (await f.QueryAsync($"select status from refunds where order_id='{orderId}' and status='Done'")).Count);
        Assert.Equal("2", (await f.QueryAsync($"select count(*) from messaging.outbox_messages where type='ticketing.ticket.refunded' and payload->>'orderId'='{orderId}'"))[0]);
        Assert.Equal("Refunded", (await f.QueryAsync($"select status from tickets where id='{tickets[0]}'"))[0]);
        Assert.Equal("0", (await f.QueryAsync($"select count(*) from tickets where sale_event_id='{sc.EventId}' and seat_id='{sc.Seats[1]}' and status in ('Active','Used','PendingDecision')"))[0]);
    }

    /// <summary>Скасування: усім чинним квиткам повернення; збій провайдера не губить повернення — воно повторюється.</summary>
    [Fact]
    public async Task Cancelled_match_refunds_everyone_and_survives_gateway_outage()
    {
        var sc = await Scenario.CreateAsync(f);
        var a = Scenario.NewFan(); var b = Scenario.NewFan();
        var orderA = await sc.BuyAsync(a, sc.Seats[0], sc.Seats[1]); var orderB = await sc.BuyAsync(b, sc.Seats[5]);
        await Postpone(sc);
        await Cancel(sc);
        Assert.Equal("0", (await f.QueryAsync($"select count(*) from tickets where sale_event_id='{sc.EventId}' and status in ('Active','PendingDecision')"))[0]);
        Assert.Equal("2", (await f.QueryAsync($"select count(*) from refunds where order_id in ('{orderA}','{orderB}') and status='Pending'"))[0]);

        var cfg = f.Services.GetRequiredService<IConfiguration>();
        cfg["Payments:FakeRefundFails"] = "true";
        try
        {
            await f.WithService<RefundService>(s => s.ProcessPendingAsync(default));
            Assert.Equal("2", (await f.QueryAsync($"select count(*) from refunds where order_id in ('{orderA}','{orderB}') and status='Pending' and attempts=1 and last_error is not null"))[0]);
        }
        finally { cfg["Payments:FakeRefundFails"] = "false"; }
        await f.WithService<RefundService>(s => s.ProcessPendingAsync(default));
        Assert.Equal("2", (await f.QueryAsync($"select count(*) from refunds where order_id in ('{orderA}','{orderB}') and status='Done'"))[0]);
        Assert.Equal("Refunded", (await f.QueryAsync($"select status from orders where id='{orderA}'"))[0]);
        await f.DrainNotificationsAsync();
        Assert.Contains(f.Emails.Sent, m => m.To == $"{a.Id:N}@fans.test" && m.Subject.Contains("скасовано"));
        await Cancel(sc);
        Assert.Equal("2", (await f.QueryAsync($"select count(*) from refunds where order_id in ('{orderA}','{orderB}')"))[0]);
        var t = (await (await f.As(a).GetAsync($"{Api}/me/tickets")).Body())[0];
        Assert.Equal("Refunded", t.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(a).GetAsync($"{Api}/me/tickets/{t.GetProperty("id").GetGuid()}/qr")).StatusCode);
    }

    /// <summary>Абонементний квиток: рішення «повернути» не створює грошового повернення.</summary>
    [Fact]
    public async Task Season_ticket_holder_refund_decision_has_no_money_refund()
    {
        var sc = await Scenario.CreateAsync(f);
        var prod = (await (await f.As(TestUser.With("TicketManager")).Send(HttpMethod.Post, $"{Api}/season-ticket-products", new
        { season = "S", kind = "HalfSeason", price = 900, validFrom = DateTimeOffset.UtcNow.AddDays(1), validTo = DateTimeOffset.UtcNow.AddDays(20) })).Body()).GetProperty("id").GetGuid();
        var fan = Scenario.NewFan();
        var req = new HttpRequestMessage(HttpMethod.Post, $"{Api}/season-tickets") { Content = System.Net.Http.Json.JsonContent.Create(new { productId = prod, seatId = sc.Seats[20] }) };
        req.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        var order = (await (await f.As(fan).SendAsync(req)).Body()).GetProperty("orderId").GetGuid();
        await sc.PayAsync(order);
        await Postpone(sc);
        var t = await OnlyTicket(fan);
        Assert.Equal(HttpStatusCode.NoContent, (await Decide(fan, t, "refund")).StatusCode);
        Assert.Equal("Cancelled", (await f.QueryAsync($"select status from tickets where id='{t}'"))[0]);
        Assert.Equal("0", (await f.QueryAsync($"select count(*) from refunds where order_id='{order}'"))[0]);
    }
}
