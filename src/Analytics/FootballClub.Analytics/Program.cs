using FootballClub.Analytics;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddObservability("analytics");
builder.Services.AddDbContext<AnalyticsDb>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Analytics")));
builder.Services.AddMessaging(builder.Configuration);
builder.Services.AddEventConsumer<AnalyticsDb>("analytics", "analytics.queue",
    r => r.Add<TestPing, TestPingHandler>("core.test.ping")
        .Add<MatchScheduled, ProjectionHandlers>("core.match.scheduled").Add<MatchRescheduled, ProjectionHandlers>("core.match.rescheduled")
        .Add<MatchPostponed, ProjectionHandlers>("core.match.postponed").Add<MatchCancelled, ProjectionHandlers>("core.match.cancelled")
        .Add<MatchPlayed, ProjectionHandlers>("core.match.played").Add<PlayerRegistered, ProjectionHandlers>("core.player.registered")
        .Add<PlayerArchived, ProjectionHandlers>("core.player.archived").Add<ClearanceChanged, ProjectionHandlers>("core.clearance.changed")
        .Add<ContractAccrued, ProjectionHandlers>("core.contract.accrued").Add<TicketSold, ProjectionHandlers>("ticketing.ticket.sold")
        .Add<TicketRefunded, ProjectionHandlers>("ticketing.ticket.refunded").Add<EntryScanned, ProjectionHandlers>("ticketing.entry.scanned")
        .Add<MembershipChanged, ProjectionHandlers>("ticketing.membership.changed"));
builder.Services.AddFootballClubAuth(builder.Configuration, audience: "analytics");

var app = builder.Build();
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider.GetRequiredService<AnalyticsDb>().Database.MigrateAsync();
}
app.UseAuthentication();
app.UseAuthorization();
app.MapObservability();
app.MapHealth();
app.MapGet("/api/v1/analytics/test/pings", [Authorize(Policy = Policies.AdminOnly)] async (AnalyticsDb db) =>
    Results.Ok(new { count = await db.ReceivedPings.CountAsync() }));
app.MapDashboardEndpoints();
app.Run();

/// <summary>Точка входу Analytics; відкрита для інтеграційних тестів.</summary>
public partial class Program;
