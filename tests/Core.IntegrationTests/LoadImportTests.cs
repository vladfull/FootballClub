using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using FootballClub.Core.IntegrationTests.Infrastructure;
using FootballClub.Core.Modules.Training;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Імпорт навантаження з CSV та API, дедуплікація, звіт, метрика, читання навантаження гравця.</summary>
[Collection(CoreCollection.Name)]
public class LoadImportTests(CoreFactory f)
{
    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");
    private const string Header = "player_external_id;date;session_type;duration_min;total_distance_m;hsr_distance_m;sprint_count;accelerations;player_load;rpe";

    /// <summary>Створює команду з одним гравцем і прив'язує йому зовнішній ідентифікатор GPS.</summary>
    internal static async Task<(Guid Team, Guid Player, string Ext)> ArrangeAsync(CoreFactory f, string? ext = null)
    {
        var team = (await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "L-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();
        var pr = await (await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Імп", lastName = "Навант" + Guid.NewGuid().ToString("N")[..5], firstNameEn = "Imp", lastNameEn = "Load", birthDate = "1999-09-09",
            nationalities = new[] { "UA" }, positions = new[] { "CM" }, teamId = team,
        })).Body();
        var player = pr.GetProperty("id").GetGuid();
        await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{player}", new { version = pr.GetProperty("version").GetUInt32(), status = "Active" });
        ext ??= "X-" + Guid.NewGuid().ToString("N")[..8];
        var put = await f.As(Admin).Send(HttpMethod.Put, $"/api/v1/players/{player}/external-ids/GPS", new { externalId = ext });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        return (team, player, ext);
    }

    internal static async Task<HttpResponseMessage> PostCsv(HttpClient c, string csv, byte[]? raw = null)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(raw ?? new UTF8Encoding(false).GetBytes(csv)), "file", "load.csv" } };
        return await c.PostAsync("/api/v1/load-imports", form);
    }

    private static string Day(int ago) => DateTime.UtcNow.AddDays(-ago).ToString("yyyy-MM-dd");

    /// <summary>Помилкові рядки не зупиняють імпорт; звіт містить коди; session_load = RPE × хвилини; метрика збільшується.</summary>
    [Fact]
    public async Task Csv_import_reports_failed_rows_and_computes_session_load()
    {
        var (team, player, ext) = await ArrangeAsync(f);
        var coach = TestUser.With("Coach").InTeams(team);
        long failed = 0;
        using var listener = new MeterListener();
        listener.InstrumentPublished = (i, l) => { if (i.Meter.Name == TrainingMetrics.MeterName && i.Name == "import_rows_failed_total") l.EnableMeasurementEvents(i); };
        listener.SetMeasurementEventCallback<long>((_, v, _, _) => Interlocked.Add(ref failed, v));
        listener.Start();
        var csv = string.Join("\n", Header,
            $"{ext};{Day(2)};Training;80;6200;410;7;35;420.5;6",
            $"{ext};{Day(1)};Training;60;5100;300;3;28;310;",
            "NOPE-1;" + Day(1) + ";Training;60;5100;300;3;28;310;5",
            $"{ext};{Day(3)};Training;80;6200;410;7;35;420;11",
            $"{ext};31.12.2025;Training;80;6200;410;7;35;420;5");
        var r = await PostCsv(f.As(coach), csv);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var rep = await r.Body();
        Assert.Equal(5, rep.GetProperty("rowsTotal").GetInt32());
        Assert.Equal(2, rep.GetProperty("rowsOk").GetInt32());
        Assert.Equal(3, rep.GetProperty("rowsFailed").GetInt32());
        var codes = rep.GetProperty("errors").EnumerateArray().Select(e => e.GetProperty("code").GetString()).ToList();
        Assert.Contains("import.player_unknown", codes); Assert.Contains("import.rpe_invalid", codes); Assert.Contains("import.date_invalid", codes);
        Assert.Equal(4, rep.GetProperty("errors")[0].GetProperty("row").GetInt32());
        Assert.True(Interlocked.Read(ref failed) >= 3);

        var from = Day(5); var to = Day(0);
        var load = await (await f.As(coach).GetAsync($"/api/v1/players/{player}/load?from={from}&to={to}")).Body();
        Assert.Equal(2, load.GetProperty("items").GetArrayLength());
        Assert.Equal(6m * 80, load.GetProperty("items")[0].GetProperty("sessionLoad").GetDecimal());
        Assert.Equal(0m, load.GetProperty("items")[1].GetProperty("sessionLoad").GetDecimal());
        var batch = await (await f.As(coach).GetAsync("/api/v1/load-imports/" + rep.GetProperty("id").GetGuid())).Body();
        Assert.Equal(3, batch.GetProperty("rowsFailed").GetInt32());
    }

    /// <summary>Повторний імпорт того самого файлу не дублює рядки (ключ: гравець + дата + тип сесії + джерело); зміна значень оновлює рядок.</summary>
    [Fact]
    public async Task Reimport_does_not_duplicate_and_updates_values()
    {
        var (team, player, ext) = await ArrangeAsync(f);
        var coach = TestUser.With("Coach").InTeams(team);
        var csv = $"{Header}\n{ext};{Day(1)};Training;60;5000;300;3;28;310;5\n{ext};{Day(2)};Recovery;30;2000;50;0;10;100;2";
        Assert.Equal(HttpStatusCode.Created, (await PostCsv(f.As(coach), csv)).StatusCode);
        var again = await (await PostCsv(f.As(coach), csv)).Body();
        Assert.Equal(2, again.GetProperty("rowsOk").GetInt32());
        Assert.Equal("2", (await f.QueryAsync($"SELECT count(*) FROM training.load_metrics WHERE player_id = '{player}'"))[0]);

        var changed = $"{Header}\n{ext};{Day(1)};Training;60;5000;300;3;28;310;8";
        await PostCsv(f.As(coach), changed);
        Assert.Equal("2", (await f.QueryAsync($"SELECT count(*) FROM training.load_metrics WHERE player_id = '{player}'"))[0]);
        Assert.Equal("480", (await f.QueryAsync($"SELECT session_load::int FROM training.load_metrics WHERE player_id = '{player}' AND session_type = 'Training'"))[0]);

        var dup = $"{Header}\n{ext};{Day(1)};Training;60;5000;300;3;28;310;8\n{ext};{Day(1)};training;60;5000;300;3;28;310;8";
        var rep = await (await PostCsv(f.As(coach), dup)).Body();
        Assert.Equal(1, rep.GetProperty("rowsFailed").GetInt32());
        Assert.Equal("import.duplicate_in_file", rep.GetProperty("errors")[0].GetProperty("code").GetString());
    }

    /// <summary>Файл без обов'язкових колонок, не UTF-8 чи порожній відхиляється цілком; роздільник «,» теж підтримується.</summary>
    [Fact]
    public async Task Invalid_files_are_rejected_and_comma_delimiter_works()
    {
        var (team, player, ext) = await ArrangeAsync(f);
        var coach = TestUser.With("Coach").InTeams(team);
        var bad = await PostCsv(f.As(coach), "player_external_id;date\nA;2026-01-01");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("import.header_invalid", (await bad.Body()).GetProperty("code").GetString());
        var enc = await PostCsv(f.As(coach), "", new byte[] { 0xCA, 0xE8, 0xF0, 0xE8, 0xEB, 0xE8, 0xF6, 0xFF });
        Assert.Equal(HttpStatusCode.BadRequest, enc.StatusCode);
        Assert.Equal("import.encoding_invalid", (await enc.Body()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await PostCsv(f.As(coach), "")).StatusCode);

        var comma = Header.Replace(';', ',') + $"\n{ext},{Day(1)},Training,60,5000,300,3,28,310.5,5";
        var ok = await (await PostCsv(f.As(coach), comma)).Body();
        Assert.Equal(1, ok.GetProperty("rowsOk").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await f.As(coach).GetAsync($"/api/v1/players/{player}/load?from={Day(3)}&to={Day(0)}")).StatusCode);
    }

    /// <summary>Рядки гравців чужих команд (поза team-scope тренера) стають помилками; імпорт дозволено лише Coach/SportsScience; читання чужого гравця — 403.</summary>
    [Fact]
    public async Task Scope_and_roles_are_enforced()
    {
        var (team, player, ext) = await ArrangeAsync(f);
        var (otherTeam, otherPlayer, otherExt) = await ArrangeAsync(f);
        var coach = TestUser.With("Coach").InTeams(team);
        var csv = $"{Header}\n{ext};{Day(1)};Training;60;5000;300;3;28;310;5\n{otherExt};{Day(1)};Training;60;5000;300;3;28;310;5";
        var rep = await (await PostCsv(f.As(coach), csv)).Body();
        Assert.Equal(1, rep.GetProperty("rowsOk").GetInt32());
        Assert.Equal("import.player_out_of_scope", rep.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(coach).GetAsync($"/api/v1/players/{otherPlayer}/load?from={Day(3)}&to={Day(0)}")).StatusCode);
        foreach (var role in new[] { "Medical", "SportingDirector", "Executive", "Legal", "Player" })
            Assert.Equal(HttpStatusCode.Forbidden, (await PostCsv(f.As(TestUser.With(role).InTeams(team)), csv)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(TestUser.With("Medical").InTeams(team)).GetAsync($"/api/v1/players/{player}/load?from={Day(3)}&to={Day(0)}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Executive")).GetAsync($"/api/v1/players/{player}/load?from={Day(3)}&to={Day(0)}")).StatusCode);
        var id = rep.GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Coach").InTeams(team)).GetAsync($"/api/v1/load-imports/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await f.As(Admin).GetAsync($"/api/v1/load-imports/{id}")).StatusCode);
    }

    /// <summary>{source:"Api"} бере дані з ITrackingProvider (FakeTrackingProvider); невідомі ідентифікатори стають помилковими рядками; повтор не дублює.</summary>
    [Fact]
    public async Task Api_import_uses_tracking_provider_and_is_idempotent()
    {
        var (team, player, _) = await ArrangeAsync(f, FakeTrackingProvider.DemoExternalIds[0] + "-" + Guid.NewGuid().ToString("N")[..4]);
        var free = (await f.QueryAsync("SELECT count(*) FROM team.player_external_ids WHERE provider = 'GPS' AND external_id = 'FT-09'"))[0] == "0";
        if (free) Assert.Equal(HttpStatusCode.OK, (await f.As(Admin).Send(HttpMethod.Put, $"/api/v1/players/{player}/external-ids/GPS", new { externalId = "FT-09" })).StatusCode);
        var coach = TestUser.With("Coach").InTeams(team);
        var body = new { source = "Api", from = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-9)), to = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-1)) };
        var r1 = await f.As(coach).Send(HttpMethod.Post, "/api/v1/load-imports", body);
        Assert.Equal(HttpStatusCode.Created, r1.StatusCode);
        var rep = await r1.Body();
        Assert.True(rep.GetProperty("rowsFailed").GetInt32() > 0);
        if (free)
        {
            Assert.True(rep.GetProperty("rowsOk").GetInt32() > 0);
            var count = (await f.QueryAsync($"SELECT count(*) FROM training.load_metrics WHERE player_id = '{player}'"))[0];
            await f.As(coach).Send(HttpMethod.Post, "/api/v1/load-imports", body);
            Assert.Equal(count, (await f.QueryAsync($"SELECT count(*) FROM training.load_metrics WHERE player_id = '{player}'"))[0]);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(coach).Send(HttpMethod.Post, "/api/v1/load-imports", new { source = "Csv", from = body.from, to = body.to })).StatusCode);
    }

    /// <summary>Зовнішній ідентифікатор унікальний у межах провайдера; керує ним лише Admin.</summary>
    [Fact]
    public async Task External_ids_are_unique_and_admin_only()
    {
        var (team, player, ext) = await ArrangeAsync(f);
        var (_, other, _) = await ArrangeAsync(f);
        var clash = await f.As(Admin).Send(HttpMethod.Put, $"/api/v1/players/{other}/external-ids/GPS", new { externalId = ext });
        Assert.Equal(HttpStatusCode.Conflict, clash.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Coach").InTeams(team)).Send(HttpMethod.Put, $"/api/v1/players/{player}/external-ids/GPS", new { externalId = "Z" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await f.As(Admin).Send(HttpMethod.Delete, $"/api/v1/players/{player}/external-ids/GPS")).StatusCode);
    }
}
