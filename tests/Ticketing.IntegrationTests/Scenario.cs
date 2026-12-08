using System.Net;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using FootballClub.Ticketing.Sales;
using FootballClub.Ticketing.Venue;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Підготовка даних і типові кроки покупця для тестів продажу.</summary>
public sealed class Scenario(TicketingFactory f)
{
    /// <summary>Подія продажу.</summary>
    public Guid EventId { get; private set; }
    /// <summary>Матч Core.</summary>
    public Guid MatchId { get; private set; }
    /// <summary>Усі місця події за порядком сектор/ряд/номер.</summary>
    public List<Guid> Seats { get; private set; } = [];

    /// <summary>Створює домашній стадіон (2 сектори × 3 ряди × 10 місць), подію з матчу й відкриває продаж.</summary>
    /// <param name="f">Фабрика тестового сервісу.</param>
    /// <param name="shelter">Місткість укриття; <c>null</c> — усі місця.</param>
    public static async Task<Scenario> CreateAsync(TicketingFactory f, int? shelter = null)
    {
        var sc = new Scenario(f) { MatchId = Guid.NewGuid() };
        await f.WithDb(async db =>
        {
            await db.Stadiums.Where(s => s.IsHome).ExecuteUpdateAsync(u => u.SetProperty(s => s.IsHome, false));
            var st = new Stadium { Name = "Сц-" + Guid.NewGuid().ToString("N")[..6], IsHome = true };
            db.Stadiums.Add(st);
            foreach (var code in new[] { "A", "B" })
            {
                var sec = new Sector { StadiumId = st.Id, Code = code, Name = "Сектор " + code };
                db.Sectors.Add(sec);
                for (var r = 1; r <= 3; r++) for (var n = 1; n <= 10; n++) db.Seats.Add(new Seat { SectorId = sec.Id, Row = r, Number = n });
            }
            await db.SaveChangesAsync();
            return 0;
        });
        await f.WithService<MatchScheduledHandler>(h => h.HandleAsync(new MatchScheduled(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(),
            sc.MatchId, "Ліга", "Суперник", DateTimeOffset.UtcNow.AddDays(5), "Home"), default));
        await f.WithDb(async db =>
        {
            var ev = await db.SaleEvents.FirstAsync(e => e.MatchId == sc.MatchId);
            sc.EventId = ev.Id;
            if (shelter is not null) ev.ShelterCapacity = shelter.Value;
            await SaleEventService.RecalculateLimitAsync(db, ev, default);
            ev.Status = SaleEventStatus.Open;
            await db.SaveChangesAsync();
            sc.Seats = await (from s in db.Seats join c in db.Sectors on s.SectorId equals c.Id
                              where db.SaleSectors.Any(x => x.SaleEventId == ev.Id && x.SectorId == c.Id)
                              orderby c.Code, s.Row, s.Number select s.Id).ToListAsync();
            return 0;
        });
        return sc;
    }

    /// <summary>Ставить вболівальника в чергу й повертає токен допуску.</summary>
    public async Task<string> AdmitAsync(TestUser fan)
    {
        var c = f.As(fan);
        var j = await c.Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{EventId}/queue");
        if (j.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException("queue: " + await j.Content.ReadAsStringAsync());
        var tok = (await j.Body()).GetProperty("queueToken").GetString();
        var st = await (await c.GetAsync($"/api/v1/ticketing/queue/{tok}")).Body();
        if (!st.GetProperty("admitted").GetBoolean()) throw new InvalidOperationException("не допущено: " + st);
        return st.GetProperty("admissionToken").GetString()!;
    }

    /// <summary>Утримання місць із допуском.</summary>
    public async Task<HttpResponseMessage> HoldAsync(TestUser fan, string admission, params Guid[] seats)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ticketing/holds") { Content = System.Net.Http.Json.JsonContent.Create(new { saleEventId = EventId, seatIds = seats }) };
        req.Headers.Add("X-Admission-Token", admission);
        return await f.As(fan).SendAsync(req);
    }

    /// <summary>Створює замовлення з утримання.</summary>
    public async Task<HttpResponseMessage> OrderAsync(TestUser fan, Guid holdId, string key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/ticketing/orders") { Content = System.Net.Http.Json.JsonContent.Create(new { holdId }) };
        req.Headers.Add("Idempotency-Key", key);
        return await f.As(fan).SendAsync(req);
    }

    /// <summary>Імітує зворотний виклик провайдера з коректним підписом.</summary>
    public async Task<HttpResponseMessage> PayAsync(Guid orderId, bool success = true)
    {
        var gw = f.Services.GetRequiredService<FakePaymentGateway>();
        var pref = "fake_" + orderId.ToString("N"); var status = success ? "success" : "failed";
        return await f.As(null).Send(HttpMethod.Post, "/api/v1/ticketing/payments/callback/fake", new { paymentRef = pref, status, signature = gw.Sign(pref, status) });
    }

    /// <summary>Повний шлях покупки: черга → утримання → замовлення; повертає ідентифікатори.</summary>
    public async Task<(Guid HoldId, Guid OrderId)> BuyUpToPaymentAsync(TestUser fan, params Guid[] seats)
    {
        var adm = await AdmitAsync(fan);
        var h = await HoldAsync(fan, adm, seats);
        if (h.StatusCode != HttpStatusCode.Created) throw new InvalidOperationException("hold: " + await h.Content.ReadAsStringAsync());
        var holdId = (await h.Body()).GetProperty("holdId").GetGuid();
        var o = await OrderAsync(fan, holdId, Guid.NewGuid().ToString());
        if (o.StatusCode != HttpStatusCode.Created) throw new InvalidOperationException("order: " + await o.Content.ReadAsStringAsync());
        return (holdId, (await o.Body()).GetProperty("orderId").GetGuid());
    }

    /// <summary>Купує й оплачує місця; повертає замовлення.</summary>
    public async Task<Guid> BuyAsync(TestUser fan, params Guid[] seats)
    {
        var (_, orderId) = await BuyUpToPaymentAsync(fan, seats);
        var pay = await PayAsync(orderId);
        if (!pay.IsSuccessStatusCode) throw new InvalidOperationException("pay: " + await pay.Content.ReadAsStringAsync());
        return orderId;
    }

    /// <summary>Видаляє всі ключі утримань події з Redis (імітація спливання TTL).</summary>
    public async Task ExpireAllHoldsAsync()
    {
        var mux = f.Services.GetRequiredService<IConnectionMultiplexer>();
        var db = mux.GetDatabase();
        foreach (var ep in mux.GetEndPoints())
            foreach (var key in mux.GetServer(ep).Keys(pattern: $"t:*{EventId:N}*"))
                await db.KeyDeleteAsync(key);
    }

    /// <summary>Новий покупець із роллю Fan.</summary>
    public static TestUser NewFan() => TestUser.With("Fan");
}
