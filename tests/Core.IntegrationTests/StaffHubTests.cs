using System.Diagnostics;
using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Хаб <c>/hubs/staff</c> — доставка зміни допуску, NeedsReview і сповіщень за ≤ 2 с лише потрібним групам.</summary>
[Collection(CoreCollection.Name)]
public class StaffHubTests(CoreFactory f)
{
    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");

    private async Task<HubConnection> ConnectAsync(TestUser u, Channel<(string Name, JsonElement Body)> inbox)
    {
        var hub = new HubConnectionBuilder().WithUrl(new Uri(f.Server.BaseAddress, "/hubs/staff"), o =>
        {
            o.Transports = HttpTransportType.LongPolling;
            o.HttpMessageHandlerFactory = _ => f.Server.CreateHandler();
            o.Headers["X-Test-User"] = u.Id.ToString();
            o.Headers["X-Test-Roles"] = string.Join(',', u.Roles);
            o.Headers["X-Test-Teams"] = string.Join(',', u.Teams);
            if (u.Mfa) o.Headers["X-Test-Mfa"] = "1";
        }).Build();
        foreach (var name in new[] { "ClearanceChanged", "SquadNeedsReview", "NotificationCreated", "ImportCompleted" })
            hub.On<JsonElement>(name, body => inbox.Writer.TryWrite((name, body)));
        await hub.StartAsync();
        return hub;
    }

    private static Channel<(string Name, JsonElement Body)> Inbox() => Channel.CreateUnbounded<(string, JsonElement)>();

    /// <summary>Чекає повідомлення з назвою <paramref name="name"/>; повідомлення інших назв не втрачаються (порядок доставки не гарантується).</summary>
    private static async Task<(string Name, JsonElement Body)?> Next(Channel<(string Name, JsonElement Body)> c, string name, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        var skipped = new List<(string Name, JsonElement Body)>();
        try
        {
            while (true)
            {
                var m = await c.Reader.ReadAsync(cts.Token);
                if (m.Name == name) return m;
                skipped.Add(m);
            }
        }
        catch (OperationCanceledException) { return null; }
        finally { foreach (var m in skipped) c.Writer.TryWrite(m); }
    }

    private async Task<(Guid Team, Guid Player, Guid Match)> ArrangeAsync()
    {
        var team = (await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/teams", new { name = "H-" + Guid.NewGuid().ToString("N")[..6], category = "FirstTeam" })).Body()).GetProperty("id").GetGuid();
        var pr = await (await f.As(Legal).Send(HttpMethod.Post, "/api/v1/players", new
        {
            firstName = "Хаб", lastName = "Живий" + Guid.NewGuid().ToString("N")[..5], firstNameEn = "Hub", lastNameEn = "Live", birthDate = "1998-08-08",
            nationalities = new[] { "UA" }, positions = new[] { "CM" }, teamId = team,
        })).Body();
        var player = pr.GetProperty("id").GetGuid();
        await f.As(Legal).Send(HttpMethod.Patch, $"/api/v1/players/{player}", new { version = pr.GetProperty("version").GetUInt32(), status = "Active" });
        var match = (await (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/matches",
            new { competition = "Ліга", opponent = "Хаб", kickoffAt = DateTimeOffset.UtcNow.AddDays(4), venue = "Home" })).Body()).GetProperty("id").GetGuid();
        return (team, player, match);
    }

    /// <summary>Тренер команди без перезавантаження отримує ClearanceChanged і SquadNeedsReview за ≤ 2 с; чужа команда — нічого.</summary>
    [Fact]
    public async Task Coach_receives_clearance_changed_and_needs_review_within_two_seconds()
    {
        var (team, player, match) = await ArrangeAsync();
        var coach = TestUser.With("Coach").InTeams(team); var doctor = TestUser.With("Medical").InTeams(team);
        var stranger = TestUser.With("Coach").InTeams(Guid.NewGuid());
        var mine = Inbox(); var other = Inbox();
        await using var c1 = await ConnectAsync(coach, mine);
        await using var c2 = await ConnectAsync(stranger, other);
        Assert.Equal(HttpStatusCode.OK, (await f.As(coach).Send(HttpMethod.Put, $"/api/v1/matches/{match}/squad", new { players = new[] { new { playerId = player, role = "Starter" } } })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await f.As(doctor).Send(HttpMethod.Post, "/api/v1/medical/cases", new { playerId = player, caseType = "Injury", severity = "Moderate", diagnosis = "д" })).StatusCode);

        var sw = Stopwatch.StartNew();
        Assert.Equal(HttpStatusCode.OK, (await f.As(doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{player}/clearance", new { status = "NotCleared", reasonPublic = "травма" })).StatusCode);
        var cc = await Next(mine, "ClearanceChanged", TimeSpan.FromSeconds(2));
        var elapsed = sw.Elapsed;
        Assert.NotNull(cc);
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"ClearanceChanged прийшов за {elapsed.TotalMilliseconds:F0} мс");
        Assert.Equal(player, cc!.Value.Body.GetProperty("playerId").GetGuid());
        Assert.Equal("NotCleared", cc.Value.Body.GetProperty("status").GetString());
        Assert.DoesNotContain("diagnosis", cc.Value.Body.ToString(), StringComparison.OrdinalIgnoreCase);
        var nr = await Next(mine, "SquadNeedsReview", TimeSpan.FromSeconds(2));
        Assert.NotNull(nr);
        Assert.Equal(match, nr!.Value.Body.GetProperty("matchId").GetGuid());
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"SquadNeedsReview прийшов за {sw.Elapsed.TotalMilliseconds:F0} мс");
        Assert.Null(await Next(other, "ClearanceChanged", TimeSpan.FromMilliseconds(500)));
    }

    /// <summary>Admin і SportingDirector (група staff:all) бачать зміни всіх команд; сповіщення йде лише власнику user:{id}.</summary>
    [Fact]
    public async Task Sporting_director_gets_all_teams_and_own_notifications()
    {
        var (team, player, _) = await ArrangeAsync();
        var directorId = Guid.NewGuid();
        await f.As(Admin).Send(HttpMethod.Post, "/api/v1/staff", new { userId = directorId, firstName = "С", lastName = "Д", position = "СД", department = "Management", teamIds = Array.Empty<Guid>() });
        var director = new TestUser(directorId, ["SportingDirector"], [], true);
        var bystander = TestUser.With("SportingDirector");
        var dInbox = Inbox(); var bInbox = Inbox();
        await using var d = await ConnectAsync(director, dInbox);
        await using var b = await ConnectAsync(bystander, bInbox);
        var doctor = TestUser.With("Medical").InTeams(team);
        await f.As(doctor).Send(HttpMethod.Post, "/api/v1/medical/cases", new { playerId = player, caseType = "Injury", severity = "Severe", diagnosis = "д" });
        await f.As(doctor).Send(HttpMethod.Put, $"/api/v1/medical/players/{player}/clearance",
            new { status = "NotCleared", reasonPublic = "травма", expectedReturnDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(40)) });
        Assert.NotNull(await Next(dInbox, "ClearanceChanged", TimeSpan.FromSeconds(2)));
        var n = await Next(dInbox, "NotificationCreated", TimeSpan.FromSeconds(2));
        Assert.NotNull(n);
        Assert.Equal("notification.long_absence", n!.Value.Body.GetProperty("titleKey").GetString());
        Assert.NotNull(await Next(bInbox, "ClearanceChanged", TimeSpan.FromSeconds(2)));
        Assert.Null(await Next(bInbox, "NotificationCreated", TimeSpan.FromMilliseconds(500)));
    }

    /// <summary>Хаб вимагає автентифікації й ролі персоналу: анонім — 401, Fan — 403.</summary>
    [Fact]
    public async Task Hub_requires_staff_authentication()
    {
        var anon = await f.As(null).PostAsync("/hubs/staff/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);
        var fan = await f.As(TestUser.With("Fan")).PostAsync("/hubs/staff/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Forbidden, fan.StatusCode);
        var coach = await f.As(TestUser.With("Coach")).PostAsync("/hubs/staff/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.OK, coach.StatusCode);
    }

    /// <summary>Після імпорту CSV автор отримує ImportCompleted {batchId} (≤ 2 с), інші користувачі — ні.</summary>
    [Fact]
    public async Task Importer_receives_import_completed()
    {
        var (team, _, ext) = await LoadImportTests.ArrangeAsync(f);
        var coach = TestUser.With("Coach").InTeams(team); var colleague = TestUser.With("Coach").InTeams(team);
        var mine = Inbox(); var theirs = Inbox();
        await using var c1 = await ConnectAsync(coach, mine);
        await using var c2 = await ConnectAsync(colleague, theirs);
        var csv = "player_external_id;date;session_type;duration_min;total_distance_m;hsr_distance_m;sprint_count;accelerations;player_load;rpe\n"
            + $"{ext};{DateTime.UtcNow.AddDays(-1):yyyy-MM-dd};Training;60;5000;300;3;28;310;5";
        var rep = await (await LoadImportTests.PostCsv(f.As(coach), csv)).Body();
        var msg = await Next(mine, "ImportCompleted", TimeSpan.FromSeconds(2));
        Assert.NotNull(msg);
        Assert.Equal(rep.GetProperty("id").GetGuid(), msg!.Value.Body.GetProperty("batchId").GetGuid());
        Assert.Null(await Next(theirs, "ImportCompleted", TimeSpan.FromMilliseconds(500)));
    }
}
