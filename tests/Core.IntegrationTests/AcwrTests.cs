using System.Net;
using System.Text;
using FootballClub.Core.IntegrationTests.Infrastructure;
using FootballClub.Core.Modules.Training;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Розрахунок ACWR (acute 7 д / chronic 28 д), пороги, крайні випадки.</summary>
public class AcwrCalculatorTests
{
    private static readonly DateOnly D0 = new(2026, 11, 1);
    private static Dictionary<DateOnly, decimal> Flat(int days, decimal perDay, DateOnly end)
    {
        var d = new Dictionary<DateOnly, decimal>();
        for (var i = 0; i < days; i++) d[end.AddDays(-i)] = perDay;
        return d;
    }

    /// <summary>Рівномірне навантаження дає ACWR = 1 і Normal.</summary>
    [Fact]
    public void Steady_load_gives_acwr_one()
    {
        var end = D0.AddDays(40);
        var r = AcwrCalculator.Compute(Flat(41, 100, end), D0, end, AcwrThresholds.Default);
        Assert.Equal(700m, r.Acute); Assert.Equal(700m, r.Chronic); Assert.Equal(1m, r.Acwr); Assert.Equal(LoadFlagKind.Normal, r.Flag);
    }

    /// <summary>Різке зростання за останній тиждень → High (&gt; 1.5); різке зниження → Low (&lt; 0.8).</summary>
    [Fact]
    public void Spike_is_high_and_drop_is_low()
    {
        var end = D0.AddDays(40);
        var spike = Flat(41, 100, end); for (var i = 0; i < 7; i++) spike[end.AddDays(-i)] = 300;
        var h = AcwrCalculator.Compute(spike, D0, end, AcwrThresholds.Default);
        Assert.Equal(2100m, h.Acute); Assert.Equal(1050m, h.Chronic); Assert.Equal(2m, h.Acwr);
        Assert.Equal(LoadFlagKind.High, h.Flag);
        var drop = Flat(41, 100, end); for (var i = 0; i < 7; i++) drop[end.AddDays(-i)] = 30;
        Assert.Equal(LoadFlagKind.Low, AcwrCalculator.Compute(drop, D0, end, AcwrThresholds.Default).Flag);
    }

    /// <summary>Межі порогів не є сигналом: ACWR рівно 1.5 чи 0.8 → Normal.</summary>
    [Fact]
    public void Threshold_boundaries_are_normal()
    {
        var end = D0.AddDays(40);
        var d = new Dictionary<DateOnly, decimal> { [end] = 150, [end.AddDays(-7)] = 50, [end.AddDays(-14)] = 100, [end.AddDays(-21)] = 100 };
        var r = AcwrCalculator.Compute(d, D0, end, AcwrThresholds.Default);
        Assert.Equal(1.5m, r.Acwr); Assert.Equal(LoadFlagKind.Normal, r.Flag);
        Assert.Equal(LoadFlagKind.High, AcwrCalculator.Compute(d, D0, end, new AcwrThresholds(1.4m, 0.8m)).Flag);
    }

    /// <summary>Менше 28 днів історії або нульове хронічне навантаження: ACWR не обчислюється, прапорця немає.</summary>
    [Fact]
    public void Insufficient_history_or_zero_chronic_gives_no_acwr()
    {
        var end = D0.AddDays(20);
        var young = AcwrCalculator.Compute(Flat(21, 100, end), D0, end, AcwrThresholds.Default);
        Assert.Null(young.Acwr); Assert.Equal(LoadFlagKind.Normal, young.Flag); Assert.Equal(700m, young.Acute);
        var later = D0.AddDays(60);
        var zero = AcwrCalculator.Compute(new Dictionary<DateOnly, decimal> { [D0] = 100 }, D0, later, AcwrThresholds.Default);
        Assert.Equal(0m, zero.Chronic); Assert.Null(zero.Acwr); Assert.Equal(LoadFlagKind.Normal, zero.Flag);
        var day28 = D0.AddDays(27);
        Assert.NotNull(AcwrCalculator.Compute(Flat(28, 100, day28), D0, day28, AcwrThresholds.Default).Acwr);
        var day27 = D0.AddDays(26);
        Assert.Null(AcwrCalculator.Compute(Flat(27, 100, day27), D0, day27, AcwrThresholds.Default).Acwr);
    }
}

/// <summary>Прапорці після імпорту, перерахунок змінених гравців, пороги в налаштуваннях.</summary>
[Collection(CoreCollection.Name)]
public class LoadFlagsApiTests(CoreFactory f)
{
    private static readonly TestUser Admin = TestUser.With("Admin");
    private const string Header = "player_external_id;date;session_type;duration_min;total_distance_m;hsr_distance_m;sprint_count;accelerations;player_load;rpe";

    private static string Csv(string ext, DateOnly from, int days, Func<int, int> rpeOf)
    {
        var sb = new StringBuilder(Header);
        for (var i = 0; i < days; i++) sb.Append($"\n{ext};{from.AddDays(i):yyyy-MM-dd};Training;100;5000;300;3;28;310;{rpeOf(i)}");
        return sb.ToString();
    }

    /// <summary>Спайк навантаження в останній тиждень дає High; зменшення — Low; не імпортований гравець — без прапорця; збереження порогів перераховує прапорці.</summary>
    [Fact]
    public async Task Import_creates_flags_and_threshold_change_recalculates()
    {
        var (team, high, hiExt) = await LoadImportTests.ArrangeAsync(f);
        var coach = TestUser.With("Coach").InTeams(team);
        var end = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)); var start = end.AddDays(-34);
        var rep = await (await LoadImportTests.PostCsv(f.As(coach), Csv(hiExt, start, 35, i => i >= 28 ? 10 : 5))).Body();
        Assert.Equal(35, rep.GetProperty("rowsOk").GetInt32());

        var flags = await (await f.As(coach).GetAsync($"/api/v1/teams/{team}/load-flags")).Body();
        Assert.Equal(end.ToString("yyyy-MM-dd"), flags.GetProperty("date").GetString());
        var row = flags.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("playerId").GetGuid() == high);
        Assert.Equal("High", row.GetProperty("flag").GetString());
        Assert.True(row.GetProperty("acwr").GetDecimal() > 1.5m);
        Assert.Equal(700, row.GetProperty("minutes7d").GetInt32());

        var early = await f.QueryAsync($"SELECT acwr IS NULL FROM training.load_flags WHERE player_id = '{high}' AND date = '{start.AddDays(10):yyyy-MM-dd}'");
        Assert.Equal("True", early[0]);

        var sum = await (await f.As(TestUser.With("Executive")).GetAsync($"/api/v1/teams/{team}/load-flags/summary")).Body();
        Assert.Equal(1, sum.GetProperty("high").GetInt32());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Executive")).GetAsync($"/api/v1/teams/{team}/load-flags")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await f.As(Admin).Send(HttpMethod.Put, "/api/v1/training/settings", new { highThreshold = 3.0m, lowThreshold = 0.8m })).StatusCode);
        try
        {
            var after = await (await f.As(coach).GetAsync($"/api/v1/teams/{team}/load-flags")).Body();
            Assert.Equal("Normal", after.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("playerId").GetGuid() == high).GetProperty("flag").GetString());
            Assert.Equal(3.0m, after.GetProperty("highThreshold").GetDecimal());
        }
        finally { await f.As(Admin).Send(HttpMethod.Put, "/api/v1/training/settings", new { highThreshold = 1.5m, lowThreshold = 0.8m }); }

        await LoadImportTests.PostCsv(f.As(coach), Csv(hiExt, end.AddDays(-6), 7, _ => 1));
        var low2 = await (await f.As(coach).GetAsync($"/api/v1/teams/{team}/load-flags")).Body();
        Assert.Equal("Low", low2.GetProperty("items").EnumerateArray().Single(x => x.GetProperty("playerId").GetGuid() == high).GetProperty("flag").GetString());
    }

    /// <summary>Налаштування порогів змінює лише Admin; некоректні значення — 400; читання доступне ролям із доступом до навантаження.</summary>
    [Fact]
    public async Task Settings_are_admin_only_and_validated()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Coach")).Send(HttpMethod.Put, "/api/v1/training/settings", new { highThreshold = 1.6m, lowThreshold = 0.7m })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Admin).Send(HttpMethod.Put, "/api/v1/training/settings", new { highThreshold = 0.5m, lowThreshold = 0.7m })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(TestUser.With("Coach")).GetAsync("/api/v1/training/settings")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Legal")).GetAsync("/api/v1/training/settings")).StatusCode);
    }
}
