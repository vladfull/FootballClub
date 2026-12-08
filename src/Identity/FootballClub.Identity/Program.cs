using System.Security.Cryptography.X509Certificates;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Identity.Data;
using FootballClub.Identity.Services;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using System.Security.Claims;
using static OpenIddict.Abstractions.OpenIddictConstants;

var builder = WebApplication.CreateBuilder(args);
builder.AddObservability("identity");
var cfg = builder.Configuration;

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<LoginAuditor>();
builder.Services.AddScoped<EmailSender>();
builder.Services.AddScoped<AdminNotifier>();
builder.Services.AddRazorPages();
builder.Services.AddDbContext<IdentityDb>(o =>
{
    o.UseNpgsql(cfg.GetConnectionString("Identity"));
    o.UseOpenIddict<Guid>();
});

builder.Services.AddIdentity<ApplicationUser, IdentityRole<Guid>>(o =>
{
    o.Password.RequiredLength = 12;
    o.Password.RequireDigit = false; o.Password.RequireLowercase = false;
    o.Password.RequireUppercase = false; o.Password.RequireNonAlphanumeric = false;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    o.Lockout.AllowedForNewUsers = true;
    o.ClaimsIdentity.UserNameClaimType = Claims.Name;
    o.ClaimsIdentity.UserIdClaimType = Claims.Subject;
    o.ClaimsIdentity.RoleClaimType = Claims.Role;
}).AddEntityFrameworkStores<IdentityDb>().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(o => o.LoginPath = "/Account/Login");

X509Certificate2 Certificate(string key) => X509CertificateLoader.LoadPkcs12(
    Convert.FromBase64String(builder.Configuration[key] ?? throw new InvalidOperationException($"{key} is not configured")), password: null);

builder.Services.AddOpenIddict()
    .AddCore(o => o.UseEntityFrameworkCore().UseDbContext<IdentityDb>().ReplaceDefaultEntities<Guid>())
    .AddServer(o =>
    {
        o.SetAuthorizationEndpointUris("connect/authorize").SetTokenEndpointUris("connect/token")
         .SetEndSessionEndpointUris("connect/logout");
        o.AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange().AllowRefreshTokenFlow().AllowClientCredentialsFlow();
        o.RegisterScopes(Scopes.OpenId, Scopes.Profile, Scopes.Email, Scopes.Roles, Scopes.OfflineAccess,
            "core.api", "analytics.api", "ticketing.api", "ticketing.entry");
        if (builder.Configuration["Identity:Issuer"] is { Length: > 0 } issuer) o.SetIssuer(new Uri(issuer));
        o.SetAccessTokenLifetime(TimeSpan.FromMinutes(10));
        o.SetRefreshTokenLifetime(TimeSpan.FromHours(8));
        o.UseReferenceRefreshTokens();
        if (builder.Environment.IsDevelopment())
            o.AddDevelopmentEncryptionCertificate().AddDevelopmentSigningCertificate();
        else
            o.AddEncryptionCertificate(Certificate("Identity:EncryptionCertificate")).AddSigningCertificate(Certificate("Identity:SigningCertificate"));
        o.DisableAccessTokenEncryption();
        o.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough()
         .EnableEndSessionEndpointPassthrough().DisableTransportSecurityRequirement();
    })
    .AddValidation(o => { o.UseLocalServer(); o.UseAspNetCore(); });

builder.Services.AddFootballClubPolicies();
builder.Services.AddOpenApi();
var app = builder.Build();

using (var scope = app.Services.CreateScope())
    await Seeder.SeedAsync(scope.ServiceProvider, app.Environment.IsDevelopment());

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapObservability();
app.MapHealth();
app.MapRazorPages();
app.MapAdminEndpoints();
app.MapPrivacyEndpoints();
if (app.Environment.IsDevelopment()) app.MapOpenApi().AllowAnonymous();

app.MapMethods("/connect/authorize", ["GET", "POST"], async (HttpContext ctx, UserManager<ApplicationUser> users,
    IdentityDb db, IOpenIddictScopeManager scopes) =>
{
    var request = ctx.GetOpenIddictServerRequest() ?? throw new InvalidOperationException();
    var auth = await ctx.AuthenticateAsync(IdentityConstants.ApplicationScheme);
    if (!auth.Succeeded)
        return Results.Challenge(new AuthenticationProperties { RedirectUri = ctx.Request.PathBase + ctx.Request.Path + QueryString.Create(ctx.Request.Query) },
            [IdentityConstants.ApplicationScheme]);

    var user = await users.GetUserAsync(auth.Principal!) ?? throw new InvalidOperationException();
    var roles = await users.GetRolesAsync(user);
    var mfaDone = auth.Principal!.HasClaim("amr", "mfa");
    if (MfaPolicy.IsRequired(roles) && !mfaDone)
        return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.LoginRequired,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "MFA is required for this account."
        }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);

    if (!user.IsActive) return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
    {
        [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.AccessDenied,
        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The account is deactivated."
    }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    return Results.SignIn(await PrincipalFactory.BuildAsync(users, db, scopes, user, request.GetScopes(), mfaDone),
        properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
});

app.MapPost("/connect/token", async (HttpContext ctx, UserManager<ApplicationUser> users, IdentityDb db, IOpenIddictScopeManager scopes) =>
{
    var request = ctx.GetOpenIddictServerRequest() ?? throw new InvalidOperationException();
    if (request.IsClientCredentialsGrantType())
    {
        var id = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, Claims.Role);
        id.SetClaim(Claims.Subject, request.ClientId).SetClaim(Claims.Name, request.ClientId);
        id.SetScopes(request.GetScopes());
        id.SetResources(await scopes.ListResourcesAsync(id.GetScopes()).ToListAsync());
        id.SetDestinations(_ => [Destinations.AccessToken]);
        return Results.SignIn(new ClaimsPrincipal(id), properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }
    var result = await ctx.AuthenticateAsync(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    var old = result.Principal!;
    var user = await users.FindByIdAsync(old.GetClaim(Claims.Subject) ?? "");
    if (user is null || !user.IsActive)
        return Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = Errors.InvalidGrant,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = "The account is deactivated."
        }), [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
    var principal = await PrincipalFactory.BuildAsync(users, db, scopes, user, old.GetScopes(), old.HasClaim("amr", "mfa"));
    return Results.SignIn(principal, properties: null, OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
});

app.MapMethods("/connect/logout", ["GET", "POST"], async (HttpContext ctx, SignInManager<ApplicationUser> sm) =>
{
    await sm.SignOutAsync();
    return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [OpenIddictServerAspNetCoreDefaults.AuthenticationScheme]);
});

app.Run();
/// <summary>Точка входу Identity; відкрита для інтеграційних тестів.</summary>
public partial class Program;
