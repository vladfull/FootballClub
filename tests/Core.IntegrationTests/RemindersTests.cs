using System.Net;
using FootballClub.Core.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Нагадування про контракти, вікна й реєстрацію (кабінет + email), налаштування строків, ідемпотентність.</summary>
[Collection(CoreCollection.Name)]
public class RemindersTests(CoreFactory f)
{
    private static readonly TestUser Admin = TestUser.With("Admin");
    private static readonly TestUser Legal = TestUser.With("Legal");
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private RecordingEmailSender Mail => f.Services.GetRequiredService<RecordingEmailSender>();

    private async Task<string> RecipientAsync(string role, Guid? userId = null)
    {
        var email = $"{role.ToLowerInvariant()}-{Guid.NewGuid():N}@test.local";
        var r = await f.As(Admin).Send(HttpMethod.Post, "/api/v1/admin/reminders/recipients", new { role, email, userId });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return email;
    }

    private async Task<Guid> ContractEndingAsync(int daysFromToday)
    {
        var r = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/contracts", new { partyType = "Staff", partyId = Guid.NewGuid(), contractType = "Staff", startDate = Today.AddYears(-1).ToString("yyyy-MM-dd"), endDate = Today.AddDays(daysFromToday).ToString("yyyy-MM-dd"), salary = 1000 });
        var id = (await r.Body()).GetProperty("id").GetGuid();
        await f.As(Legal).Send(HttpMethod.Post, $"/api/v1/contracts/{id}/activate");
        return id;
    }

    private Task<HttpResponseMessage> RunAsync(DateOnly asOf) => f.As(Admin).Send(HttpMethod.Post, $"/api/v1/admin/reminders/run?asOf={asOf:yyyy-MM-dd}");

    private async Task<List<string>> ThresholdsAsync(Guid target) =>
        await f.QueryAsync($"select threshold_days from notifications.reminders where target_id = '{target}' order by threshold_days desc");

    /// <summary>Лише Admin (з MFA) керує нагадуваннями.</summary>
    [Fact]
    public async Task Admin_endpoints_are_admin_only()
    {
        foreach (var role in new[] { "Legal", "SportingDirector", "HR", "Finance", "Executive", "Coach" })
        {
            var u = TestUser.With(role) with { Mfa = true };
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(u).GetAsync("/api/v1/admin/reminders/settings")).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await f.As(u).Send(HttpMethod.Post, "/api/v1/admin/reminders/run")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(Admin.WithoutMfa()).GetAsync("/api/v1/admin/reminders/settings")).StatusCode);
    }

    /// <summary>Строки за замовчуванням 180/90/30 і 14/3; налаштовуються з валідацією.</summary>
    [Fact]
    public async Task Settings_have_defaults_and_are_configurable()
    {
        var s = await (await f.As(Admin).GetAsync("/api/v1/admin/reminders/settings")).Body();
        Assert.Equal([180, 90, 30], s.GetProperty("contractDays").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Equal([14, 3], s.GetProperty("transferWindowDays").EnumerateArray().Select(x => x.GetInt32()));
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Admin).Send(HttpMethod.Put, "/api/v1/admin/reminders/settings", new { contractDays = new int[0], transferWindowDays = new[] { 14 }, registrationDays = new[] { 3 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Admin).Send(HttpMethod.Put, "/api/v1/admin/reminders/settings", new { contractDays = new[] { 30, 30 }, transferWindowDays = new[] { 14 }, registrationDays = new[] { 3 } })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/admin/reminders/recipients", new { role = "Coach", email = "x@y.z" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Admin).Send(HttpMethod.Post, "/api/v1/admin/reminders/recipients", new { role = "Legal" })).StatusCode);
    }

    /// <summary>Зміна строків змінює пороги: контракт за 60 днів при порогах 60/7 дає поріг 60.</summary>
    [Fact]
    public async Task Custom_thresholds_are_used()
    {
        var email = await RecipientAsync("Legal");
        var id = await ContractEndingAsync(55);
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await f.As(Admin).Send(HttpMethod.Put, "/api/v1/admin/reminders/settings", new { contractDays = new[] { 60, 7 }, transferWindowDays = new[] { 14, 3 }, registrationDays = new[] { 14, 3 } })).StatusCode);
            await RunAsync(Today);
            Assert.Equal(["60"], await ThresholdsAsync(id));
            Assert.Contains(Mail.Sent, m => m.To == email);
        }
        finally { await f.As(Admin).Send(HttpMethod.Put, "/api/v1/admin/reminders/settings", new { contractDays = new[] { 180, 90, 30 }, transferWindowDays = new[] { 14, 3 }, registrationDays = new[] { 14, 3 } }); }
    }

    /// <summary>Нагадування за 180, 90 і 30 днів — по одному на поріг, без дублів при повторних запусках.</summary>
    [Fact]
    public async Task Contract_reminders_at_180_90_30_are_idempotent()
    {
        var email = await RecipientAsync("Legal");
        var id = await ContractEndingAsync(100);
        Assert.Equal(HttpStatusCode.OK, (await RunAsync(Today)).StatusCode);
        await RunAsync(Today);
        Assert.Equal(["180"], await ThresholdsAsync(id));
        await RunAsync(Today.AddDays(15));
        await RunAsync(Today.AddDays(15));
        await RunAsync(Today.AddDays(70));
        await RunAsync(Today.AddDays(75));
        Assert.Equal(["180", "90", "30"], await ThresholdsAsync(id));
        var mine = Mail.Sent.Where(m => m.To == email).ToList();
        Assert.Equal(3, mine.Count);
        Assert.Contains("Спливає контракт", mine[0].Subject);
        Assert.Equal(1, (await f.QueryAsync($"select count(*) from notifications.reminders where target_id = '{id}' and threshold_days = 30"))[0] == "1" ? 1 : 0);
    }

    /// <summary>Чернетки й подальші за горизонтом контракти не дають нагадувань.</summary>
    [Fact]
    public async Task Draft_and_far_contracts_are_ignored()
    {
        await RecipientAsync("Legal");
        var far = await ContractEndingAsync(400);
        var draft = (await (await f.As(Legal).Send(HttpMethod.Post, "/api/v1/contracts", new { partyType = "Staff", partyId = Guid.NewGuid(), contractType = "Staff", startDate = "2026-01-01", endDate = Today.AddDays(10).ToString("yyyy-MM-dd"), salary = 1 })).Body()).GetProperty("id").GetGuid();
        await RunAsync(Today);
        Assert.Empty(await ThresholdsAsync(far)); Assert.Empty(await ThresholdsAsync(draft));
    }

    /// <summary>Трансферне вікно: за 14 і 3 дні до закриття та до строку реєстрації; адресати — Legal/SD/Finance, а HR листа не отримує.</summary>
    [Fact]
    public async Task Window_closing_and_registration_deadline_at_14_and_3_days()
    {
        var legal = await RecipientAsync("Legal"); var fin = await RecipientAsync("Finance"); var hr = await RecipientAsync("HR");
        var w = await f.As(Legal).Send(HttpMethod.Post, "/api/v1/transfer-windows", new { name = "Вікно-" + Guid.NewGuid().ToString("N")[..5], opensAt = Today.AddDays(-30).ToString("yyyy-MM-dd"), closesAt = Today.AddDays(14).ToString("yyyy-MM-dd"), registrationDeadline = Today.AddDays(14).ToString("yyyy-MM-dd") });
        var id = (await w.Body()).GetProperty("id").GetGuid();
        await RunAsync(Today); await RunAsync(Today);
        var kinds = await f.QueryAsync($"select kind || ':' || threshold_days from notifications.reminders where target_id = '{id}' order by kind");
        Assert.Equal(["RegistrationDeadline:14", "TransferDeadline:14"], kinds);
        await RunAsync(Today.AddDays(11));
        kinds = await f.QueryAsync($"select kind || ':' || threshold_days from notifications.reminders where target_id = '{id}' order by kind, threshold_days desc");
        Assert.Equal(["RegistrationDeadline:14", "RegistrationDeadline:3", "TransferDeadline:14", "TransferDeadline:3"], kinds);
        Assert.Contains(Mail.Sent, m => m.To == legal && m.Subject.Contains("Закривається трансферне вікно"));
        Assert.Contains(Mail.Sent, m => m.To == fin && m.Subject.Contains("Закривається трансферне вікно"));
        Assert.DoesNotContain(Mail.Sent, m => m.To == hr && m.Subject.Contains("вікно"));
        Assert.DoesNotContain(Mail.Sent, m => m.To == fin && m.Subject.Contains("реєстрації"));
    }

    /// <summary>Канал «кабінет»: сповіщення з'являється в <c>/notifications</c> адресата, без дублів.</summary>
    [Fact]
    public async Task In_app_notification_is_created_once()
    {
        var user = TestUser.With("Legal");
        await RecipientAsync("Legal", user.Id);
        var id = await ContractEndingAsync(20);
        await RunAsync(Today); await RunAsync(Today);
        var list = await (await f.As(user).GetAsync("/api/v1/notifications")).Body();
        var mine = list.GetProperty("items").EnumerateArray().Where(n => n.GetProperty("titleKey").GetString() == "notification.reminder.contract_expiry" && n.GetProperty("payload").GetProperty("targetId").GetGuid() == id).ToList();
        Assert.Single(mine);
        Assert.Equal(20, mine[0].GetProperty("payload").GetProperty("daysLeft").GetInt32());
    }

    /// <summary>Збій SMTP не губить нагадування: запис лишається недоставленим і доставляється наступним запуском, кабінетне сповіщення не дублюється.</summary>
    [Fact]
    public async Task Email_failure_is_retried_without_duplicating_in_app()
    {
        var user = TestUser.With("Legal");
        var email = await RecipientAsync("Legal", user.Id);
        var id = await ContractEndingAsync(10);
        Mail.Fail = true;
        try { await RunAsync(Today); } finally { Mail.Fail = false; }
        Assert.Equal("", (await f.QueryAsync($"select coalesce(sent_at::text, '') from notifications.reminders where target_id = '{id}'"))[0]);
        Assert.DoesNotContain(Mail.Sent, m => m.To == email);
        await RunAsync(Today);
        Assert.NotEqual("", (await f.QueryAsync($"select coalesce(sent_at::text, '') from notifications.reminders where target_id = '{id}'"))[0]);
        Assert.Single(Mail.Sent, m => m.To == email);
        var list = await (await f.As(user).GetAsync("/api/v1/notifications")).Body();
        Assert.Single(list.GetProperty("items").EnumerateArray(), n => n.GetProperty("payload").TryGetProperty("targetId", out var t) && t.GetGuid() == id);
    }
}
