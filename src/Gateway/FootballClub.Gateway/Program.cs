using System.Threading.RateLimiting;
using FootballClub.BuildingBlocks.Web;

var builder = WebApplication.CreateBuilder(args);
builder.AddObservability("gateway");
builder.Services.AddReverseProxy().LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));
builder.Services.AddFootballClubAuth(builder.Configuration, audience: "gateway");
var defaultLimit = builder.Configuration.GetValue("RateLimiting:DefaultPerMinute", 600);
var ticketingLimit = builder.Configuration.GetValue("RateLimiting:TicketingPerMinute", 6000);
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx =>
    {
        var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "anon";
        var ticketing = ctx.Request.Path.StartsWithSegments("/api/v1/ticketing");
        return RateLimitPartition.GetFixedWindowLimiter(ticketing ? "t:" + ip : "d:" + ip,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = ticketing ? ticketingLimit : defaultLimit, Window = TimeSpan.FromMinutes(1) });
    });
});
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? ["http://localhost:5173", "http://localhost:5174"]).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();
app.Use((ctx, next) =>
{
    var headers = ctx.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers.ContentSecurityPolicy = "frame-ancestors 'none'";
    return next();
});
app.UseRateLimiter();
app.UseCors();
if (!app.Environment.IsDevelopment()) { app.UseHsts(); app.UseHttpsRedirection(); }
app.UseAuthentication();
app.UseAuthorization();
app.MapObservability();
app.MapHealth();
app.MapReverseProxy();
app.Run();
