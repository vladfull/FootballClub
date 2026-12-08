using System.Net;
using System.Text;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.IntegrationTests.Infrastructure;
using FootballClub.Ticketing.Venue;
using Xunit;

namespace FootballClub.Ticketing.IntegrationTests;

/// <summary>Розрахунок ліміту продажу.</summary>
public class SaleLimitTests
{
    /// <summary>Ліміт — менше з місткості відкритих секторів і місткості укриття.</summary>
    [Theory]
    [InlineData(new[] { 100, 200 }, 1000, 300)]
    [InlineData(new[] { 100, 200 }, 250, 250)]
    [InlineData(new[] { 100, 200 }, 0, 0)]
    [InlineData(new int[0], 500, 0)]
    public void Limit_is_min_of_open_sectors_and_shelter(int[] sectors, int shelter, int expected) =>
        Assert.Equal(expected, SaleLimits.Calculate(sectors, shelter));

    /// <summary>Від'ємна місткість не дає від'ємного ліміту; ліміт ніколи не перевищує укриття.</summary>
    [Fact]
    public void Limit_never_exceeds_shelter_nor_negative()
    {
        Assert.Equal(0, SaleLimits.Calculate([10], -5));
        for (var shelter = 0; shelter < 50; shelter += 7) Assert.True(SaleLimits.Calculate([20, 20, 20], shelter) <= shelter);
    }
}

/// <summary>Стадіон, сектори, місця, події продажу.</summary>
[Collection(TicketingCollection.Name)]
public class VenueTests(TicketingFactory f)
{
    private static readonly TestUser Manager = TestUser.With("TicketManager");

    private async Task<(Guid Stadium, Guid A, Guid B, Guid Away)> StadiumAsync(bool home = true)
    {
        var c = f.As(Manager);
        var st = await (await c.Send(HttpMethod.Post, "/api/v1/ticketing/stadiums", new { name = "Тест-" + Guid.NewGuid().ToString("N")[..6], city = "Київ", isHome = home })).Body();
        var id = st.GetProperty("id").GetGuid();
        async Task<Guid> Sector(string code, bool away = false) =>
            (await (await c.Send(HttpMethod.Post, $"/api/v1/ticketing/stadiums/{id}/sectors", new { code, name = "S" + code, isAwayFans = away })).Body()).GetProperty("id").GetGuid();
        var a = await Sector("a"); var b = await Sector("B"); var away = await Sector("Z", true);
        var csv = new StringBuilder("sector_code;row;number;is_accessible\n");
        foreach (var s in new[] { "A", "B", "Z" }) for (var r = 1; r <= 2; r++) for (var n = 1; n <= 5; n++) csv.Append($"{s};{r};{n};{(n == 1 ? 1 : 0)}\n");
        var imp = await c.PostAsync($"/api/v1/ticketing/stadiums/{id}/seats/import", new StringContent(csv.ToString(), Encoding.UTF8, "text/csv"));
        Assert.Equal(HttpStatusCode.OK, imp.StatusCode);
        return (id, a, b, away);
    }

    private async Task<Guid> ScheduleAsync(int? shelter = null)
    {
        var matchId = Guid.NewGuid();
        await f.WithService<MatchScheduledHandler>(h => h.HandleAsync(
            new MatchScheduled(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), matchId, "Ліга", "Суперник", DateTimeOffset.UtcNow.AddDays(7), "Home"), default));
        var ev = await f.WithDb(db => Task.FromResult(db.SaleEvents.Single(e => e.MatchId == matchId)));
        if (shelter is not null) Assert.Equal(HttpStatusCode.OK, (await f.As(Manager).Send(HttpMethod.Patch, $"/api/v1/ticketing/sale-events/{ev.Id}", new { shelterCapacity = shelter })).StatusCode);
        return ev.Id;
    }

    /// <summary>CSV: коректні рядки імпортуються, помилки й дублікати повідомляються.</summary>
    [Fact]
    public async Task Csv_import_reports_errors_and_skips_duplicates()
    {
        var (id, _, _, _) = await StadiumAsync(false);
        var csv = "sector_code;row;number;is_accessible\nA;1;1;0\nA;9;9;1\nQ;1;1;0\nA;x;1;0\nA;1;1;0\n";
        var r = await (await f.As(Manager).PostAsync($"/api/v1/ticketing/stadiums/{id}/seats/import", new StringContent(csv, Encoding.UTF8, "text/csv"))).Body();
        Assert.Equal(1, r.GetProperty("imported").GetInt32());
        Assert.Equal(2, r.GetProperty("skipped").GetInt32());
        Assert.Equal(2, r.GetProperty("errors").GetArrayLength());
        var sectors = await (await f.As(Manager).GetAsync($"/api/v1/ticketing/stadiums/{id}/sectors")).Body();
        Assert.Equal(31, sectors.EnumerateArray().Sum(s => s.GetProperty("seatCount").GetInt32()));
    }

    /// <summary>Матриця ролей: запис — лише TicketManager; без токена — 401.</summary>
    [Fact]
    public async Task Role_matrix_for_venue_management()
    {
        var body = new { name = "X" };
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).Send(HttpMethod.Post, "/api/v1/ticketing/stadiums", body)).StatusCode);
        foreach (var role in new[] { "Fan", "Coach", "Admin", "Marketing", "Executive" })
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With(role)).Send(HttpMethod.Post, "/api/v1/ticketing/stadiums", body)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await f.As(Manager).Send(HttpMethod.Post, "/api/v1/ticketing/stadiums", body)).StatusCode);
    }

    /// <summary>Подія з core.match.scheduled: створюється один раз, ліміт = min(відкриті сектори, укриття), гостьовий сектор закритий.</summary>
    [Fact]
    public async Task Scheduled_home_match_creates_sale_event_with_limit()
    {
        var (_, _, _, _) = await StadiumAsync();
        var matchId = Guid.NewGuid();
        var e = new MatchScheduled(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), matchId, "Ліга", "Динамо", DateTimeOffset.UtcNow.AddDays(3), "Home");
        await f.WithService<MatchScheduledHandler>(h => h.HandleAsync(e, default));
        await f.WithService<MatchScheduledHandler>(h => h.HandleAsync(e with { EventId = Guid.NewGuid() }, default));
        await f.WithService<MatchScheduledHandler>(h => h.HandleAsync(new MatchScheduled(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), Guid.NewGuid(), "Ліга", "X", DateTimeOffset.UtcNow, "Away"), default));
        var evs = await f.WithDb(db => Task.FromResult(db.SaleEvents.Where(x => x.MatchId == matchId).ToList()));
        var ev = Assert.Single(evs);
        Assert.Equal(SaleEventStatus.Draft, ev.Status);
        Assert.Equal(30, ev.ShelterCapacity);
        Assert.Equal(20, ev.SaleLimit);
        Assert.Equal(HttpStatusCode.NotFound, (await f.As(null).GetAsync($"/api/v1/ticketing/sale-events/{ev.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(Manager).GetAsync($"/api/v1/ticketing/sale-events/{ev.Id}")).StatusCode);
    }

    /// <summary>Ліміт ніколи не перевищує shelter_capacity; закриття/відкриття сектора перераховує ліміт.</summary>
    [Fact]
    public async Task Limit_follows_shelter_and_open_sectors()
    {
        var (_, a, _, away) = await StadiumAsync();
        var id = await ScheduleAsync(shelter: 12);
        var c = f.As(Manager);
        var ev = await (await c.GetAsync($"/api/v1/ticketing/sale-events/{id}")).Body();
        Assert.Equal(12, ev.GetProperty("saleLimit").GetInt32());
        ev = await (await c.Send(HttpMethod.Patch, $"/api/v1/ticketing/sale-events/{id}", new { sectors = new[] { new { sectorId = a, isOpen = false } } })).Body();
        Assert.Equal(10, ev.GetProperty("saleLimit").GetInt32());
        ev = await (await c.Send(HttpMethod.Patch, $"/api/v1/ticketing/sale-events/{id}", new { sectors = new[] { new { sectorId = away, isOpen = true } } })).Body();
        Assert.Equal(12, ev.GetProperty("saleLimit").GetInt32());
        var bad = await c.Send(HttpMethod.Patch, $"/api/v1/ticketing/sale-events/{id}", new { shelterCapacity = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("ticketing.sale_event.invalid_shelter", (await bad.Body()).GetProperty("code").GetString());
    }

    /// <summary>Відкрити продаж із нульовим лімітом не можна; open/pause/close — дозволені переходи.</summary>
    [Fact]
    public async Task Open_pause_close_transitions_and_zero_limit_guard()
    {
        await StadiumAsync();
        var zero = await ScheduleAsync(shelter: 0);
        var c = f.As(Manager);
        var r = await c.Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{zero}/open");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("ticketing.sale_event.no_capacity", (await r.Body()).GetProperty("code").GetString());

        var id = await ScheduleAsync();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await c.Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/pause")).StatusCode);
        Assert.Equal("Open", (await (await c.Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/open")).Body()).GetProperty("status").GetString());
        Assert.Equal("Paused", (await (await c.Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/pause")).Body()).GetProperty("status").GetString());
        Assert.Equal("Closed", (await (await c.Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/close")).Body()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Fan")).Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/open")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(null).GetAsync("/api/v1/ticketing/sale-events")).StatusCode);
    }

    /// <summary>Ціни: кожен сектор має категорію; схема стадіону доступна анонімно.</summary>
    [Fact]
    public async Task Prices_and_anonymous_seat_map()
    {
        var (_, a, b, away) = await StadiumAsync();
        var id = await ScheduleAsync();
        var c = f.As(Manager);
        await c.Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/open");
        var partial = await c.Send(HttpMethod.Put, $"/api/v1/ticketing/sale-events/{id}/prices", new
        {
            categories = new[] { new { name = "VIP", price = 900m } }, sectors = new[] { new { sectorId = a, category = "VIP" } },
        });
        Assert.Equal("ticketing.prices.sector_without_price", (await partial.Body()).GetProperty("code").GetString());
        var ok = await c.Send(HttpMethod.Put, $"/api/v1/ticketing/sale-events/{id}/prices", new
        {
            categories = new[] { new { name = "VIP", price = 900m }, new { name = "Basic", price = 250m } },
            sectors = new[] { new { sectorId = a, category = "VIP" }, new { sectorId = b, category = "Basic" }, new { sectorId = away, category = "Basic" } },
        });
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        var map = await (await f.As(null).GetAsync($"/api/v1/ticketing/sale-events/{id}/seat-map")).Body();
        var sa = map.EnumerateArray().Single(s => s.GetProperty("code").GetString() == "A");
        Assert.Equal(900m, sa.GetProperty("price").GetDecimal());
        Assert.Equal(10, sa.GetProperty("available").GetInt32());
        Assert.False(map.EnumerateArray().Single(s => s.GetProperty("code").GetString() == "Z").GetProperty("isOpen").GetBoolean());
        var seats = await (await f.As(null).GetAsync($"/api/v1/ticketing/sale-events/{id}/seat-map/A")).Body();
        Assert.Equal(10, seats.GetArrayLength());
        Assert.Equal("Available", seats[0].GetProperty("status").GetString());
        var list = await (await f.As(null).GetAsync("/api/v1/ticketing/sale-events")).Body();
        Assert.Equal(250m, list.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id).GetProperty("minPrice").GetDecimal());
    }

    /// <summary>Події Core змінюють продаж: перенесення, призупинення, відновлення, скасування, зміна часу.</summary>
    [Fact]
    public async Task Match_events_drive_sale_event_status()
    {
        await StadiumAsync();
        var matchId = Guid.NewGuid();
        await f.WithService<MatchScheduledHandler>(h => h.HandleAsync(new MatchScheduled(Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), matchId, "Ліга", "Зоря", DateTimeOffset.UtcNow.AddDays(9), "Home"), default));
        var id = await f.WithDb(db => Task.FromResult(db.SaleEvents.Single(x => x.MatchId == matchId).Id));
        await f.As(Manager).Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/open");
        async Task<string> Status() => (await (await f.As(Manager).GetAsync($"/api/v1/ticketing/sale-events/{id}")).Body()).GetProperty("status").GetString()!;
        var t0 = DateTimeOffset.UtcNow;

        await f.WithService<MatchSuspendedHandler>(h => h.HandleAsync(new MatchSuspended(Guid.NewGuid(), t0, Guid.NewGuid(), matchId, "погода"), default));
        Assert.Equal("Paused", await Status());
        await f.WithService<MatchResumedHandler>(h => h.HandleAsync(new MatchResumed(Guid.NewGuid(), t0, Guid.NewGuid(), matchId, null), default));
        Assert.Equal("Open", await Status());
        await f.WithService<MatchRescheduledHandler>(h => h.HandleAsync(new MatchRescheduled(Guid.NewGuid(), t0, Guid.NewGuid(), matchId, t0.AddDays(9), t0.AddDays(12)), default));
        var ev = await (await f.As(Manager).GetAsync($"/api/v1/ticketing/sale-events/{id}")).Body();
        Assert.True(Math.Abs((ev.GetProperty("kickoffAt").GetDateTimeOffset() - t0.AddDays(12)).TotalSeconds) < 1);
        await f.WithService<MatchPostponedHandler>(h => h.HandleAsync(new MatchPostponed(Guid.NewGuid(), t0, Guid.NewGuid(), matchId, "тривога", null), default));
        Assert.Equal("Postponed", await Status());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Manager).Send(HttpMethod.Post, $"/api/v1/ticketing/sale-events/{id}/open")).StatusCode);
        await f.WithService<MatchCancelledHandler>(h => h.HandleAsync(new MatchCancelled(Guid.NewGuid(), t0, Guid.NewGuid(), matchId, "форс-мажор"), default));
        Assert.Equal("Cancelled", await Status());
    }
}
