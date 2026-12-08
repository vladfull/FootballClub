using System.Net;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.Core.IntegrationTests.Infrastructure;
using FootballClub.IntegrationEvents;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Надходження з подій Ticketing, місячні нарахування, експорт для бухгалтерії, доступ лише Finance з MFA.</summary>
[Collection(CoreCollection.Name)]
public class FinanceTests(CoreFactory f)
{
    private static TestUser Fin => TestUser.With("Finance") with { Mfa = true };
    private static readonly string[] AllRoles =
        ["Admin", "Coach", "Medical", "SportsScience", "Scout", "SportingDirector", "Legal", "HR", "TicketManager", "Marketing", "Finance", "Executive", "Player", "Fan"];

    private async Task Handle<T>(T e) where T : IntegrationEvent
    {
        using var scope = f.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IIntegrationEventHandler<T>>().HandleAsync(e, default);
    }

    private static TicketSold Sold(Guid eventId, DateTimeOffset at, decimal amount) =>
        new(eventId, at, Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid()], Guid.NewGuid(), Guid.NewGuid(), ["A"], amount);

    /// <summary>Повторна доставка однієї події не створює дубль; повернення й абонемент створюють свої рядки.</summary>
    [Fact]
    public async Task Ticketing_events_create_idempotent_revenue_rows()
    {
        var at = new DateTimeOffset(2031, 5, 10, 12, 0, 0, TimeSpan.Zero);
        var id = Guid.NewGuid();
        await Handle(Sold(id, at, 600m)); await Handle(Sold(id, at, 600m));
        await Handle(new TicketRefunded(Guid.NewGuid(), at, Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid()], 300m));
        await Handle(new SeasonTicketSold(Guid.NewGuid(), at, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 5000m));
        Assert.Equal("1", (await f.QueryAsync($"select count(*) from finance.revenue_entries where source_event_id='{id}'"))[0]);
        Assert.Equal("3", (await f.QueryAsync("select count(*) from finance.revenue_entries where posted_on = '2031-05-10'"))[0]);
    }

    /// <summary>Лише Finance з MFA читає й експортує; усім іншим і Finance без MFA — 403.</summary>
    [Fact]
    public async Task Role_matrix_requires_finance_with_mfa()
    {
        foreach (var role in AllRoles)
        {
            var u = TestUser.With(role) with { Mfa = true };
            var expected = role == "Finance" ? HttpStatusCode.OK : HttpStatusCode.Forbidden;
            Assert.True(expected == (await f.As(u).Send(HttpMethod.Get, "/api/v1/finance/revenue")).StatusCode, role);
            Assert.Equal(expected, (await f.As(u).Send(HttpMethod.Get, "/api/v1/finance/accruals")).StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Finance") with { Mfa = false }).Send(HttpMethod.Get, "/api/v1/finance/revenue")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await f.As(null).Send(HttpMethod.Get, "/api/v1/finance/revenue")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await f.As(TestUser.With("Legal") with { Mfa = true }).Send(HttpMethod.Post, "/api/v1/finance/exports?period=2031-05")).StatusCode);
    }

    /// <summary>Повторний експорт того самого періоду не містить уже експортованих рядків; формат CSV; запис у access_log.</summary>
    [Fact]
    public async Task Re_export_of_same_period_skips_exported_rows()
    {
        var at = new DateTimeOffset(2032, 3, 5, 9, 0, 0, TimeSpan.Zero);
        var first = Guid.NewGuid();
        await Handle(Sold(first, at, 450m));
        await Handle(new TicketRefunded(Guid.NewGuid(), at, Guid.NewGuid(), Guid.NewGuid(), [Guid.NewGuid()], 150m));
        var r1 = await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/exports?period=2032-03");
        Assert.Equal(HttpStatusCode.OK, r1.StatusCode);
        var csv1 = (await r1.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal("row_id;posted_on;entry_type;direction;amount;currency;reference;description", csv1[0]);
        Assert.Equal(3, csv1.Length);
        Assert.Contains(csv1, l => l.Contains(";2032-03-05;TicketSale;Income;450.00;UAH;"));
        Assert.Contains(csv1, l => l.Contains(";TicketRefund;Expense;150.00;UAH;"));

        var second = Guid.NewGuid();
        await Handle(Sold(second, at.AddDays(1), 90m));
        var csv2 = (await (await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/exports?period=2032-03")).Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, csv2.Length);
        Assert.Contains(";90.00;UAH;", csv2[1]);
        var csv3 = (await (await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/exports?period=2032-03")).Content.ReadAsStringAsync()).TrimStart('\uFEFF').Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(csv3);
        Assert.Equal(HttpStatusCode.BadRequest, (await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/exports?period=2032-13")).StatusCode);
        Assert.True(int.Parse((await f.QueryAsync("select count(*) from audit.access_log where resource_type='FinanceExport' and action='Export'"))[0]) >= 3);
    }

    /// <summary>Нарахування: пропорційно дням, ідемпотентно за (контракт, місяць), подія без імен, експорт включає нарахування.</summary>
    [Fact]
    public async Task Monthly_accrual_is_prorated_idempotent_and_published()
    {
        var legal = TestUser.With("Legal") with { Mfa = true };
        var pid = Guid.NewGuid();
        var r = await f.As(legal).Send(HttpMethod.Post, "/api/v1/contracts", new { partyType = "Staff", partyId = pid, contractType = "Staff", startDate = "2020-01-16", endDate = "2040-01-01", salary = 3100m, currency = "EUR" });
        var cid = (await r.Body()).GetProperty("id").GetGuid();
        await f.As(legal).Send(HttpMethod.Post, $"/api/v1/contracts/{cid}/activate");

        var run = await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/accruals/run?period=2020-01");
        Assert.Equal(HttpStatusCode.OK, run.StatusCode);
        Assert.Equal("1600.00", (await f.QueryAsync($"select amount::text from finance.accruals where contract_id='{cid}' and period='2020-01-01'"))[0]);
        await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/accruals/run?period=2020-01");
        Assert.Equal("1", (await f.QueryAsync($"select count(*) from finance.accruals where contract_id='{cid}'"))[0]);
        await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/accruals/run?period=2020-02");
        Assert.Equal("3100.00", (await f.QueryAsync($"select amount::text from finance.accruals where contract_id='{cid}' and period='2020-02-01'"))[0]);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/accruals/run?period=2999-01")).StatusCode);

        var ev = (await f.QueryAsync($"select payload::text from messaging.outbox_messages where type='core.contract.accrued' and payload->>'contractId'='{cid}' order by occurred_at limit 1"))[0];
        Assert.Contains("\"partyType\": \"Staff\"", ev);
        Assert.DoesNotContain("firstName", ev);

        var csv = (await (await f.As(Fin).Send(HttpMethod.Post, "/api/v1/finance/exports?period=2020-01")).Content.ReadAsStringAsync());
        Assert.Contains($";ContractAccrual;Expense;1600.00;EUR;{cid};", csv);
    }
}
