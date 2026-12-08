using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Host;
using FootballClub.IntegrationEvents;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using FootballClub.Core.Modules.Team;
using FootballClub.Core.Modules.Training;
using FootballClub.Core.Modules.Medical;
using FootballClub.Core.Modules.Scouting;
using FootballClub.Core.Modules.Contracts;
using FootballClub.Core.Modules.Finance;
using FootballClub.Core.Modules.Audit;
using FootballClub.Core.Modules.Privacy;
using FootballClub.Core.Modules.Notifications;

var builder = WebApplication.CreateBuilder(args);
builder.AddObservability("core");
builder.Services.AddModuleDatabase<CoreDb>(builder.Configuration, CoreDatabase.MessagingSchema, o => new CoreDb(o));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddMessaging(builder.Configuration);
builder.Services.AddOutboxDispatcher<CoreDb>();
builder.Services.AddEventConsumer<CoreDb>("core", "core.queue", r => r.AddFinanceHandlers());
builder.Services.AddFootballClubAuth(builder.Configuration, audience: "core");
var signalR = builder.Services.AddSignalR();
if (builder.Configuration["Redis:ConnectionString"] is { Length: > 0 } redis) signalR.AddStackExchangeRedis(redis, o => o.Configuration.ChannelPrefix = StackExchange.Redis.RedisChannel.Literal("footballclub"));
builder.Services.AddSingleton<IStaffRealtime, SignalRStaffRealtime>();
builder.Services.AddTeamModule(builder.Configuration);
builder.Services.AddTrainingModule(builder.Configuration);
builder.Services.AddMedicalModule(builder.Configuration);
builder.Services.AddScoutingModule(builder.Configuration);
builder.Services.AddContractsModule(builder.Configuration);
builder.Services.AddFinanceModule(builder.Configuration);
builder.Services.AddPrivacyModule(builder.Configuration);
builder.Services.AddAuditModule(builder.Configuration);
builder.Services.AddNotificationsModule(builder.Configuration);

builder.Services.AddFieldEncryption(builder.Configuration);
builder.Services.AddOpenApi();
var app = builder.Build();
if (app.Environment.IsDevelopment() || app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await CoreDatabaseMigrator.RunAsync(app.Services.GetServices<IModuleMigrator>(), app.Configuration);
    await FieldEncryption.BackfillAsync(app.Configuration, EncryptedColumns.All);
    if (app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Seed:Demo")) await FootballClub.Core.Modules.Team.TeamDevSeeder.SeedAsync(app.Services);
if (app.Configuration.GetValue<bool>("Seed:Demo")) await FootballClub.Core.Modules.Notifications.NotificationsDevSeeder.SeedAsync(app.Services);
}
app.UseAuthentication();
app.UseAuthorization();
app.MapObservability();
app.MapHealth();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();
app.MapHub<StaffHub>("/hubs/staff");
app.MapAuditEndpoints();
app.MapTeamModuleEndpoints();
app.MapMedicalModuleEndpoints();
app.MapTrainingModuleEndpoints();
app.MapScoutingModuleEndpoints();
app.MapContractsModuleEndpoints();
app.MapNotificationsEndpoints();
app.MapFinanceEndpoints();
app.MapPrivacyEndpoints();

app.MapPost("/api/v1/test/ping", [Authorize(Policy = Policies.AdminOnly)] async (CoreDb db, string? message) =>
{
    var e = new TestPing(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.NewGuid(), message ?? "ping");
    db.AddOutboxEvent(e);
    await db.SaveChangesAsync();
    return Results.Accepted(value: new { e.EventId });
});
app.Run();

/// <summary>Доступ до точки входу для інтеграційних тестів.</summary>
public partial class Program;
