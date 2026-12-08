using FootballClub.Ticketing.Loyalty;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing;
using FootballClub.Ticketing.Sales;
using FootballClub.Ticketing.Venue;
using StackExchange.Redis;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.AddObservability("ticketing");
builder.Services.AddDbContext<TicketingDb>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("Ticketing")));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddMessaging(builder.Configuration);
builder.Services.AddMessageChannels();
builder.Services.AddSingleton<IConnectionMultiplexer>(_ =>
    ConnectionMultiplexer.Connect(builder.Configuration["Redis:ConnectionString"] ?? "localhost:6379,abortConnect=false"));
builder.Services.AddSingleton<ISeatHoldStore, RedisSeatHoldStore>();
builder.Services.AddSingleton<ISaleQueue, RedisSaleQueue>();
builder.Services.AddSingleton<FakePaymentGateway>();
builder.Services.AddSingleton<IPaymentGateway>(sp => sp.GetRequiredService<FakePaymentGateway>());
builder.Services.AddScoped<LoyaltyService>();
builder.Services.AddScoped<IMembershipLookup>(sp => sp.GetRequiredService<LoyaltyService>());
builder.Services.AddScoped<ILoyaltyHook>(sp => sp.GetRequiredService<LoyaltyService>());
builder.Services.AddScoped<HoldService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<SeasonTicketService>();
builder.Services.AddScoped<RefundService>();
builder.Services.AddScoped<EntryService>();
builder.Services.AddScoped<IAttendanceHook>(sp => sp.GetRequiredService<LoyaltyService>());
builder.Services.AddScoped<PostponementService>();
builder.Services.AddHostedService<TicketingMaintenanceWorker>();
builder.Services.AddOutboxDispatcher<TicketingDb>();
builder.Services.AddEventConsumer<TicketingDb>("ticketing", "ticketing.queue", r => r
    .Add<MatchScheduled, MatchScheduledHandler>("core.match.scheduled")
    .Add<MatchRescheduled, MatchRescheduledHandler>("core.match.rescheduled")
    .Add<MatchPostponed, MatchPostponedHandler>("core.match.postponed")
    .Add<MatchSuspended, MatchSuspendedHandler>("core.match.suspended")
    .Add<MatchResumed, MatchResumedHandler>("core.match.resumed")
    .Add<MatchCancelled, MatchCancelledHandler>("core.match.cancelled")
    .Add<NotificationRequested, NotificationRequestedHandler>("ticketing.notification.requested"));
builder.Services.AddFootballClubAuth(builder.Configuration, audience: "ticketing");

builder.Services.AddOpenApi();
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TicketingDb>();
    await db.Database.MigrateAsync();
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue("Ticketing:SeedDemo", true)) await TicketingDevSeeder.SeedAsync(db);
}
app.UseAuthentication();
app.UseAuthorization();
app.MapObservability();
app.MapHealth();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
app.MapVenueEndpoints();
app.MapSaleEventEndpoints();
app.MapSalesEndpoints();
app.MapSeasonTicketEndpoints();
app.MapPostponementEndpoints();
app.MapEntryEndpoints();
app.MapLoyaltyEndpoints();
app.MapPrivacyEndpoints();
app.Run();

/// <summary>Точка входу для інтеграційних тестів (<c>WebApplicationFactory</c>).</summary>
public partial class Program;
