using System.Net;
using System.Text.Json;
using FootballClub.IntegrationEvents;
using Xunit;

namespace FootballClub.Analytics.IntegrationTests;

/// <summary>Проєкції з подій і правила доступу до панелей.</summary>
[Collection(AnalyticsCollection.Name)]
public sealed class DashboardTests(AnalyticsFactory f)
{
    private static T E<T>(Func<Guid, DateTimeOffset, Guid, T> make, DateTimeOffset? at = null) => make(Guid.NewGuid(), at ?? DateTimeOffset.UtcNow, Guid.NewGuid());

    [Fact]
    public async Task Squad_readiness_is_projected_and_team_scoped()
    {
        Guid team = Guid.NewGuid(), other = Guid.NewGuid(), p1 = Guid.NewGuid(), p2 = Guid.NewGuid(), p3 = Guid.NewGuid();
        await f.Handle(async h =>
        {
            await h.HandleAsync(E((i, t, c) => new PlayerRegistered(i, t, c, p1, team)), default);
            await h.HandleAsync(E((i, t, c) => new PlayerRegistered(i, t, c, p2, team)), default);
            await h.HandleAsync(E((i, t, c) => new PlayerRegistered(i, t, c, p3, other)), default);
            await h.HandleAsync(E((i, t, c) => new ClearanceChanged(i, t, c, p2, team, "NotCleared", null)), default);
        });
        var coach = f.As(["Coach"], [team]);
        var b = await (await coach.GetAsync("/api/v1/analytics/dashboards/squad-readiness")).Body();
        Assert.Equal(1, b.GetProperty("counts").GetProperty("cleared").GetInt32());
        Assert.Equal(1, b.GetProperty("counts").GetProperty("notCleared").GetInt32());
        Assert.Equal(2, b.GetProperty("players").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await coach.GetAsync($"/api/v1/analytics/dashboards/squad-readiness?teamId={other}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(["Fan"]).GetAsync("/api/v1/analytics/dashboards/squad-readiness")).StatusCode);
    }

    [Fact]
    public async Task Executive_gets_aggregates_without_player_ids()
    {
        Guid team = Guid.NewGuid(), p = Guid.NewGuid();
        await f.Handle(async h =>
        {
            await h.HandleAsync(E((i, t, c) => new PlayerRegistered(i, t, c, p, team)), default);
            await h.HandleAsync(E((i, t, c) => new ClearanceChanged(i, t, c, p, team, "NotCleared", null), DateTimeOffset.UtcNow.AddDays(-10)), default);
            await h.HandleAsync(E((i, t, c) => new ClearanceChanged(i, t, c, p, team, "Cleared", null)), default);
        });
        var exec = f.As(["Executive"]);
        var sq = await (await exec.GetAsync("/api/v1/analytics/dashboards/squad-readiness")).Body();
        Assert.Equal(JsonValueKind.Null, sq.GetProperty("players").ValueKind);
        var inj = await (await exec.GetAsync("/api/v1/analytics/dashboards/injuries")).Body();
        Assert.Equal(JsonValueKind.Null, inj.GetProperty("items").ValueKind);
        Assert.True(inj.GetProperty("totalDays").GetInt32() >= 10);
        Assert.DoesNotContain(p.ToString(), await (await exec.GetAsync("/api/v1/analytics/dashboards/injuries")).Content.ReadAsStringAsync());
        var med = await (await f.As(["Medical"], [team]).GetAsync("/api/v1/analytics/dashboards/injuries")).Body();
        Assert.Contains(med.GetProperty("items").EnumerateArray(), x => x.GetProperty("playerId").GetGuid() == p);
    }

    [Fact]
    public async Task Ticket_sales_and_attendance_are_idempotent_and_refund_aware()
    {
        var match = Guid.NewGuid(); Guid t1 = Guid.NewGuid(), t2 = Guid.NewGuid();
        var sold = E((i, t, c) => new TicketSold(i, t, c, Guid.NewGuid(), [t1, t2], Guid.NewGuid(), match, ["A"], 300m,
            [new TicketLine(t1, "A", 100m), new TicketLine(t2, "B", 200m)]));
        var scan = E((i, t, c) => new EntryScanned(i, t, c, match, "A", t));
        await f.Handle(async h =>
        {
            await h.HandleAsync(E((i, t, c) => new MatchScheduled(i, t, c, match, "L", "Rivals", DateTimeOffset.UtcNow, "Home")), default);
            await h.HandleAsync(sold, default); await h.HandleAsync(sold, default);
            await h.HandleAsync(scan, default); await h.HandleAsync(scan, default);
        });
        var tm = f.As(["TicketManager"]);
        var s = await (await tm.GetAsync($"/api/v1/analytics/dashboards/ticket-sales?matchId={match}")).Body();
        Assert.Equal(2, s.GetProperty("tickets").GetInt32());
        Assert.Equal(300m, s.GetProperty("revenue").GetDecimal());
        await f.Handle(h => h.HandleAsync(E((i, t, c) => new TicketRefunded(i, t, c, Guid.NewGuid(), [t2], 200m)), default));
        s = await (await tm.GetAsync($"/api/v1/analytics/dashboards/ticket-sales?matchId={match}")).Body();
        Assert.Equal(1, s.GetProperty("tickets").GetInt32());
        Assert.Equal(100m, s.GetProperty("revenue").GetDecimal());
        var a = await (await tm.GetAsync("/api/v1/analytics/dashboards/attendance")).Body();
        var item = a.GetProperty("items").EnumerateArray().First(x => x.GetProperty("matchId").GetGuid() == match);
        Assert.Equal(1, item.GetProperty("scanned").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(["Coach"]).GetAsync("/api/v1/analytics/dashboards/ticket-sales")).StatusCode);
    }

    [Fact]
    public async Task Contract_costs_require_mfa_and_aggregate_by_month()
    {
        var period = new DateOnly(DateTime.UtcNow.Month >= 7 ? DateTime.UtcNow.Year : DateTime.UtcNow.Year - 1, 8, 1);
        var c1 = Guid.NewGuid(); var ev = E((i, t, c) => new ContractAccrued(i, t, c, c1, "Player", Guid.NewGuid(), period, 1000m, "UAH"));
        await f.Handle(async h =>
        {
            await h.HandleAsync(ev, default); await h.HandleAsync(ev, default);
            await h.HandleAsync(E((i, t, c) => new ContractAccrued(i, t, c, Guid.NewGuid(), "Player", Guid.NewGuid(), period, 500m, "UAH")), default);
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(["Finance"], mfa: false).GetAsync("/api/v1/analytics/dashboards/contract-costs")).StatusCode);
        var b = await (await f.As(["Finance"]).GetAsync("/api/v1/analytics/dashboards/contract-costs")).Body();
        Assert.Contains(b.GetProperty("items").EnumerateArray(), x => x.GetProperty("amount").GetDecimal() == 1500m && x.GetProperty("contracts").GetInt32() == 2);
    }

    [Fact]
    public async Task Membership_stats_hold_no_personal_data()
    {
        var fan = Guid.NewGuid();
        await f.Handle(h => h.HandleAsync(E((i, t, c) => new MembershipChanged(i, t, c, fan, "Silver", true)), default));
        var b = await (await f.As(["Marketing"]).GetAsync("/api/v1/analytics/dashboards/membership")).Body();
        Assert.True(b.GetProperty("members").GetInt32() >= 1);
        var cols = await f.ColumnNamesAsync();
        Assert.DoesNotContain(cols, c => c.Contains("email", StringComparison.OrdinalIgnoreCase) || c.Contains("name", StringComparison.OrdinalIgnoreCase) && !c.StartsWith("received_pings"));
        Assert.DoesNotContain(cols, c => c.Contains("phone", StringComparison.OrdinalIgnoreCase) || c.Contains("diagnos", StringComparison.OrdinalIgnoreCase));
    }
}
