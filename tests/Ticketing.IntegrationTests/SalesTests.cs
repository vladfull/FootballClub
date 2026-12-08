using System.Net;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using FootballClub.Ticketing.Sales;
using FootballClub.Ticketing.Venue;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using StackExchange.Redis;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Черга → утримання → замовлення → оплата → квиток з QR.</summary>
[Collection(TicketingCollection.Name)]
public class SalesTests(TicketingFactory f)
{
    private const string Api = "/api/v1/ticketing";

    private static async Task<T> Code<T>(HttpResponseMessage r, Func<System.Text.Json.JsonElement, T> pick) => pick(await r.Body());

    /// <summary>Повний шлях: квиток створюється після оплати, QR доступний власнику, лист з QR і подія sold.</summary>
    [Fact]
    public async Task Full_purchase_flow_creates_ticket_with_qr_email_and_event()
    {
        var sc = await Scenario.CreateAsync(f);
        var fan = Scenario.NewFan();
        var (holdId, orderId) = await sc.BuyUpToPaymentAsync(fan, sc.Seats[0], sc.Seats[1]);

        var orders = await (await f.As(fan).GetAsync($"{Api}/me/orders")).Body();
        Assert.Equal("PendingPayment", orders[0].GetProperty("status").GetString());
        var mt = await f.As(fan).GetAsync($"{Api}/me/tickets");
        Assert.True(mt.IsSuccessStatusCode, await mt.Content.ReadAsStringAsync());
        Assert.Empty((await mt.Body()).EnumerateArray());

        var page = await f.As(null).GetAsync($"{Api}/payments/fake/fake_{orderId:N}");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await sc.PayAsync(orderId)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await sc.PayAsync(orderId)).StatusCode);

        var tickets = (await (await f.As(fan).GetAsync($"{Api}/me/tickets")).Body()).EnumerateArray().ToList();
        Assert.Equal(2, tickets.Count);
        Assert.All(tickets, t => Assert.Equal("Active", t.GetProperty("status").GetString()));
        var qr = await f.As(fan).GetAsync($"{Api}/me/tickets/{tickets[0].GetProperty("id").GetGuid()}/qr");
        Assert.Equal("image/svg+xml", qr.Content.Headers.ContentType!.MediaType);
        Assert.Contains("<svg", await qr.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(Scenario.NewFan()).GetAsync($"{Api}/me/tickets/{tickets[0].GetProperty("id").GetGuid()}/qr")).StatusCode);

        var tokens = await f.QueryAsync($"select qr_token from tickets where order_id = '{orderId}'");
        Assert.Equal(2, tokens.Distinct().Count());
        Assert.All(tokens, t => Assert.Equal(22, t.Length));

        Assert.Single(await f.QueryAsync($"select id from messaging.outbox_messages where type='ticketing.ticket.sold' and payload->>'orderId'='{orderId}'"));
        await f.DrainNotificationsAsync();
        var mail = f.Emails.Sent.Single(m => m.To == $"{fan.Id:N}@fans.test" && m.Body.Contains(tokens[0]));
        Assert.Contains("data:image/png;base64", mail.Body);
        Assert.Contains("Суперник", mail.Subject);

        var other = Scenario.NewFan();
        var r = await sc.HoldAsync(other, await sc.AdmitAsync(other), sc.Seats[0]);
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("ticketing.hold.conflict", (await r.Body()).GetProperty("code").GetString());
    }

    /// <summary>Idempotency-Key: повтор повертає те саме замовлення (200), без ключа — 400, чужий ключ — 409.</summary>
    [Fact]
    public async Task Order_creation_is_idempotent()
    {
        var sc = await Scenario.CreateAsync(f);
        var fan = Scenario.NewFan();
        var adm = await sc.AdmitAsync(fan);
        var holdId = (await (await sc.HoldAsync(fan, adm, sc.Seats[5])).Body()).GetProperty("holdId").GetGuid();
        var key = Guid.NewGuid().ToString();
        var first = await sc.OrderAsync(fan, holdId, key);
        var second = await sc.OrderAsync(fan, holdId, key);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal((await first.Body()).GetProperty("orderId").GetGuid(), (await second.Body()).GetProperty("orderId").GetGuid());
        Assert.Equal("1", (await f.QueryAsync($"select count(*) from orders where idempotency_key='{key}'"))[0]);
        var again = await sc.OrderAsync(fan, holdId, Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await sc.OrderAsync(Scenario.NewFan(), holdId, key)).StatusCode);
        var noKey = await f.As(fan).Send(HttpMethod.Post, $"{Api}/orders", new { holdId });
        Assert.Equal(HttpStatusCode.BadRequest, noKey.StatusCode);
        Assert.Equal("ticketing.order.idempotency_key_required", (await noKey.Body()).GetProperty("code").GetString());
    }

    /// <summary>500 паралельних спроб утримати одне місце — рівно одне успішне, і рівно один квиток після оплати.</summary>
    [Fact]
    public async Task Five_hundred_parallel_attempts_on_one_seat_sell_exactly_one_ticket()
    {
        await f.WithDb(async db => { await db.Settings.Where(s => s.Key == SettingKeys.QueueAdmitBatch).ExecuteDeleteAsync(); db.Settings.Add(new Setting { Key = SettingKeys.QueueAdmitBatch, Value = "1000" }); await db.SaveChangesAsync(); return 0; });
        try
        {
            var sc = await Scenario.CreateAsync(f);
            var fans = Enumerable.Range(0, 500).Select(_ => Scenario.NewFan()).ToList();
            var adm = await Task.WhenAll(fans.Select(sc.AdmitAsync));
            var seat = sc.Seats[0];
            var results = await Task.WhenAll(fans.Select((fan, i) => Task.Run(() => sc.HoldAsync(fan, adm[i], seat))));
            Assert.Equal(1, results.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(499, results.Count(r => r.StatusCode == HttpStatusCode.Conflict));
            var winner = Array.FindIndex(results, r => r.StatusCode == HttpStatusCode.Created);
            var holdId = (await results[winner].Body()).GetProperty("holdId").GetGuid();
            var order = await sc.OrderAsync(fans[winner], holdId, "k-" + holdId);
            await sc.PayAsync((await order.Body()).GetProperty("orderId").GetGuid());
            Assert.Equal("1", (await f.QueryAsync($"select count(*) from tickets where sale_event_id='{sc.EventId}' and seat_id='{seat}'"))[0]);
        }
        finally { await f.WithDb(async db => { await db.Settings.Where(s => s.Key == SettingKeys.QueueAdmitBatch).ExecuteDeleteAsync(); return 0; }); }
    }

    /// <summary>Останній рубіж захисту від подвійного продажу: навіть без Redis унікальний індекс БД не пускає друге «живе» місце.</summary>
    [Fact]
    public async Task Database_unique_index_blocks_double_ticket_for_one_seat()
    {
        var sc = await Scenario.CreateAsync(f);
        var seat = sc.Seats[3];
        var outcomes = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(async () =>
        {
            try
            {
                return await f.WithDb(async db =>
                {
                    db.Tickets.Add(new Ticket { SaleEventId = sc.EventId, SeatId = seat, FanId = Guid.NewGuid(), Price = 1 });
                    await db.SaveChangesAsync();
                    return true;
                });
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" }) { return false; }
        })));
        Assert.Equal(1, outcomes.Count(x => x));
    }

    /// <summary>Неоплачене утримання спливає за TTL і місце знову доступне; прострочене замовлення стає Expired.</summary>
    [Fact]
    public async Task Unpaid_hold_and_order_expire_and_free_the_seat()
    {
        var sc = await Scenario.CreateAsync(f);
        var a = Scenario.NewFan(); var b = Scenario.NewFan();
        var admA = await sc.AdmitAsync(a);
        var h = await sc.HoldAsync(a, admA, sc.Seats[0], sc.Seats[1]);
        Assert.Equal(HttpStatusCode.Created, h.StatusCode);
        var expires = (await h.Body()).GetProperty("expiresAt").GetDateTimeOffset();
        Assert.InRange((expires - DateTimeOffset.UtcNow).TotalMinutes, 9, 10.1);
        var admB = await sc.AdmitAsync(b);
        Assert.Equal(HttpStatusCode.Conflict, (await sc.HoldAsync(b, admB, sc.Seats[0])).StatusCode);

        var mux = f.Services.GetRequiredService<IConnectionMultiplexer>();
        await mux.GetDatabase().KeyExpireAsync($"t:hold:{sc.EventId:N}:{sc.Seats[0]:N}", TimeSpan.FromSeconds(1));
        await Task.Delay(2200);
        Assert.Equal(HttpStatusCode.Created, (await sc.HoldAsync(b, admB, sc.Seats[0])).StatusCode);
        var map = await (await f.As(null).GetAsync($"{Api}/sale-events/{sc.EventId}/seat-map/A")).Body();
        Assert.Equal("Held", map[0].GetProperty("status").GetString());

        var c = Scenario.NewFan();
        var (_, orderId) = await sc.BuyUpToPaymentAsync(c, sc.Seats[7]);
        await f.QueryAsync($"update orders set expires_at = now() - interval '1 minute' where id='{orderId}' returning 1");
        await f.WithService<OrderService>(async s => Assert.True(await s.ExpireAsync(DateTimeOffset.UtcNow, default) >= 1));
        Assert.Equal("Expired", (await f.QueryAsync($"select status from orders where id='{orderId}'"))[0]);
        var d = Scenario.NewFan();
        Assert.Equal(HttpStatusCode.Created, (await sc.HoldAsync(d, await sc.AdmitAsync(d), sc.Seats[7])).StatusCode);
    }

    /// <summary>Ліміт продажу: не більше sale_limit місць, і при паралельних спробах теж.</summary>
    [Fact]
    public async Task Sale_limit_is_enforced_even_under_parallel_holds()
    {
        var sc = await Scenario.CreateAsync(f, shelter: 3);
        var fans = Enumerable.Range(0, 12).Select(_ => Scenario.NewFan()).ToList();
        var adm = await Task.WhenAll(fans.Select(sc.AdmitAsync));
        var res = await Task.WhenAll(fans.Select((fan, i) => Task.Run(() => sc.HoldAsync(fan, adm[i], sc.Seats[i]))));
        Assert.Equal(3, res.Count(r => r.StatusCode == HttpStatusCode.Created));
        var rejected = res.First(r => r.StatusCode != HttpStatusCode.Created);
        Assert.Equal("ticketing.sale.limit_reached", (await rejected.Body()).GetProperty("code").GetString());
    }

    /// <summary>Оплата після спливання, коли місце вже купив інший: замовлення скасовується, гроші повертаються автоматично.</summary>
    [Fact]
    public async Task Late_payment_for_a_seat_sold_to_someone_else_is_refunded()
    {
        var sc = await Scenario.CreateAsync(f);
        var a = Scenario.NewFan(); var b = Scenario.NewFan();
        var (_, orderA) = await sc.BuyUpToPaymentAsync(a, sc.Seats[2]);
        await sc.ExpireAllHoldsAsync();
        await sc.BuyAsync(b, sc.Seats[2]);
        Assert.Equal(HttpStatusCode.NoContent, (await sc.PayAsync(orderA)).StatusCode);
        Assert.Equal("Cancelled", (await f.QueryAsync($"select status from orders where id='{orderA}'"))[0]);
        Assert.Equal("Done", (await f.QueryAsync($"select status from refunds where order_id='{orderA}'"))[0]);
        Assert.Equal("0", (await f.QueryAsync($"select count(*) from tickets where order_id='{orderA}'"))[0]);
        Assert.Equal("1", (await f.QueryAsync($"select count(*) from tickets where sale_event_id='{sc.EventId}' and seat_id='{sc.Seats[2]}'"))[0]);
    }

    /// <summary>Підпис зворотного виклику перевіряється; невдала оплата скасовує замовлення й звільняє місця.</summary>
    [Fact]
    public async Task Callback_requires_valid_signature_and_failed_payment_frees_seats()
    {
        var sc = await Scenario.CreateAsync(f);
        var fan = Scenario.NewFan();
        var (_, orderId) = await sc.BuyUpToPaymentAsync(fan, sc.Seats[4]);
        var forged = await f.As(null).Send(HttpMethod.Post, $"{Api}/payments/callback/fake", new { paymentRef = "fake_" + orderId.ToString("N"), status = "success", signature = "00" });
        Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);
        Assert.Equal("PendingPayment", (await f.QueryAsync($"select status from orders where id='{orderId}'"))[0]);
        Assert.Equal(HttpStatusCode.NoContent, (await sc.PayAsync(orderId, success: false)).StatusCode);
        Assert.Equal("Cancelled", (await f.QueryAsync($"select status from orders where id='{orderId}'"))[0]);
        var other = Scenario.NewFan();
        Assert.Equal(HttpStatusCode.Created, (await sc.HoldAsync(other, await sc.AdmitAsync(other), sc.Seats[4])).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(null).Send(HttpMethod.Post, $"{Api}/payments/callback/other", new { })).StatusCode);
    }

    /// <summary>Матриця ролей і правила продажу: потрібна роль Fan, допуск із черги, відкритий продаж, ліміт місць у замовленні.</summary>
    [Fact]
    public async Task Role_matrix_and_sale_rules()
    {
        var sc = await Scenario.CreateAsync(f);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).Send(HttpMethod.Post, $"{Api}/sale-events/{sc.EventId}/queue")).StatusCode);
        foreach (var role in new[] { "TicketManager", "Admin", "Coach" })
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With(role)).Send(HttpMethod.Post, $"{Api}/sale-events/{sc.EventId}/queue")).StatusCode);
        var fan = Scenario.NewFan();
        var noAdm = await f.As(fan).Send(HttpMethod.Post, $"{Api}/holds", new { saleEventId = sc.EventId, seatIds = new[] { sc.Seats[0] } });
        Assert.Equal(HttpStatusCode.Forbidden, noAdm.StatusCode);
        Assert.Equal("ticketing.queue.not_admitted", (await noAdm.Body()).GetProperty("code").GetString());
        var adm = await sc.AdmitAsync(fan);
        Assert.Equal(HttpStatusCode.Forbidden, (await sc.HoldAsync(Scenario.NewFan(), adm, sc.Seats[0])).StatusCode);
        var tooMany = await sc.HoldAsync(fan, adm, sc.Seats.Take(7).ToArray());
        Assert.Equal("ticketing.hold.too_many_seats", (await tooMany.Body()).GetProperty("code").GetString());
        var tok = (await (await f.As(fan).Send(HttpMethod.Post, $"{Api}/sale-events/{sc.EventId}/queue")).Body()).GetProperty("queueToken").GetString();
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Scenario.NewFan()).GetAsync($"{Api}/queue/{tok}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(fan).GetAsync($"{Api}/queue/nonexistent")).StatusCode);
        await f.WithDb(async db => { await db.SaleEvents.Where(e => e.Id == sc.EventId).ExecuteUpdateAsync(u => u.SetProperty(e => e.Status, SaleEventStatus.Paused)); return 0; });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await sc.HoldAsync(fan, adm, sc.Seats[0])).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Scenario.NewFan()).Send(HttpMethod.Post, $"{Api}/sale-events/{sc.EventId}/queue")).StatusCode);
    }

    /// <summary>Черга: одночасно допускається задана кількість; члени клубу проходять першими; DELETE утримання звільняє місця.</summary>
    [Fact]
    public async Task Queue_admits_in_order_members_first_and_hold_can_be_deleted()
    {
        await f.WithDb(async db => { await db.Settings.Where(s => s.Key == SettingKeys.QueueAdmitBatch).ExecuteDeleteAsync(); db.Settings.Add(new Setting { Key = SettingKeys.QueueAdmitBatch, Value = "1" }); await db.SaveChangesAsync(); return 0; });
        try
        {
            var sc = await Scenario.CreateAsync(f);
            var first = Scenario.NewFan(); var second = Scenario.NewFan(); var member = Scenario.NewFan();
            await f.As(member).Send(HttpMethod.Post, $"{Api}/me/membership");
            async Task<(string Tok, int Pos)> Join(TestUser u)
            {
                var b = await (await f.As(u).Send(HttpMethod.Post, $"{Api}/sale-events/{sc.EventId}/queue")).Body();
                return (b.GetProperty("queueToken").GetString()!, b.GetProperty("position").GetInt32());
            }
            async Task<System.Text.Json.JsonElement> Poll(TestUser u, string tok) => await (await f.As(u).GetAsync($"{Api}/queue/{tok}")).Body();
            var (t1, p1) = await Join(first); var (t2, p2) = await Join(second); var (tm, pm) = await Join(member);
            Assert.Equal(1, p1); Assert.Equal(2, p2);
            Assert.Equal(1, pm);
            var s1 = await Poll(first, t1); var sm = await Poll(member, tm);
            Assert.True(sm.GetProperty("admitted").GetBoolean() || s1.GetProperty("admitted").GetBoolean());
            Assert.False((await Poll(second, t2)).GetProperty("admitted").GetBoolean());
            Assert.Equal(1, (await Join(first)).Pos > 0 ? 1 : 0);
            var admitted = sm.GetProperty("admitted").GetBoolean() ? member : first;
            var admittedTok = sm.GetProperty("admitted").GetBoolean() ? tm : t1;
            var adm = (await Poll(admitted, admittedTok)).GetProperty("admissionToken").GetString()!;
            var hold = await (await sc.HoldAsync(admitted, adm, sc.Seats[0])).Body();
            var holdId = hold.GetProperty("holdId").GetGuid();
            Assert.Equal(HttpStatusCode.NoContent, (await f.As(admitted).Send(HttpMethod.Delete, $"{Api}/holds/{holdId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await f.As(admitted).Send(HttpMethod.Delete, $"{Api}/holds/{holdId}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await f.As(second).Send(HttpMethod.Delete, $"{Api}/holds/{Guid.NewGuid()}")).StatusCode);
            var orderId = (await (await sc.OrderAsync(admitted, (await (await sc.HoldAsync(admitted, adm, sc.Seats[0])).Body()).GetProperty("holdId").GetGuid(), "q-" + Guid.NewGuid())).Body()).GetProperty("orderId").GetGuid();
            await sc.PayAsync(orderId);
            var other = admitted == member ? first : member;
            var otherTok = admitted == member ? t1 : tm;
            var next = await Poll(other, otherTok);
            Assert.True(next.GetProperty("admitted").GetBoolean(), "після покупки черга просувається");
        }
        finally { await f.WithDb(async db => { await db.Settings.Where(s => s.Key == SettingKeys.QueueAdmitBatch).ExecuteDeleteAsync(); return 0; }); }
    }

    /// <summary>Після спливу допуску повторний вхід у чергу працює з першої спроби.</summary>
    [Fact]
    public async Task Rejoin_after_expired_admission_is_admitted_on_first_attempt()
    {
        var sc = await Scenario.CreateAsync(f);
        var fan = Scenario.NewFan();
        var old = await sc.AdmitAsync(fan);
        var mux = f.Services.GetRequiredService<IConnectionMultiplexer>();
        var db = mux.GetDatabase();
        var admitted = $"t:qadm:{sc.EventId:N}";
        foreach (var m in await db.SortedSetRangeByRankAsync(admitted))
        {
            await db.SortedSetAddAsync(admitted, m, 1);
            await db.KeyDeleteAsync($"t:admfan:{sc.EventId:N}:{m}");
        }
        await db.KeyDeleteAsync($"t:adm:{old}");

        var fresh = await sc.AdmitAsync(fan);
        Assert.NotEqual(old, fresh);
    }

    /// <summary>Профіль: мова листів змінюється й впливає на шаблон; метрики існують.</summary>
    [Fact]
    public async Task Profile_language_and_metrics()
    {
        var fan = Scenario.NewFan();
        var p = await (await f.As(fan).Send(HttpMethod.Patch, $"{Api}/me/profile", new { language = "en" })).Body();
        Assert.Equal("en", p.GetProperty("language").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(fan).Send(HttpMethod.Patch, $"{Api}/me/profile", new { language = "de" })).StatusCode);
        var sc = await Scenario.CreateAsync(f);
        await sc.BuyAsync(fan, sc.Seats[9]);
        await f.DrainNotificationsAsync();
        Assert.Contains(f.Emails.Sent, m => m.To == $"{fan.Id:N}@fans.test" && m.Subject.StartsWith("Your tickets"));
        var seen = new HashSet<string>();
        using var l = new System.Diagnostics.Metrics.MeterListener { InstrumentPublished = (i, ml) => { if (i.Meter.Name == TicketingMetrics.MeterName) { seen.Add(i.Name); ml.EnableMeasurementEvents(i); } } };
        l.Start();
        Assert.Contains("orders_created_total", seen); Assert.Contains("seat_hold_conflicts_total", seen); Assert.Contains("queue_length", seen);
    }
}
