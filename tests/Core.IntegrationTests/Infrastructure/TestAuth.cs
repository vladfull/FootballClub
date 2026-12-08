using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FootballClub.Core.IntegrationTests.Infrastructure;

/// <summary>Тестова автентифікація: користувач задається заголовками запиту (замість JWT від Identity).</summary>
public sealed class TestAuthHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    /// <summary>Назва схеми.</summary>
    public const string SchemeName = "Test";

    /// <inheritdoc />
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("X-Test-User", out var user)) return Task.FromResult(AuthenticateResult.NoResult());
        var claims = new List<Claim> { new("sub", user.ToString()) };
        foreach (var r in Request.Headers["X-Test-Roles"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)) claims.Add(new Claim("role", r));
        foreach (var t in Request.Headers["X-Test-Teams"].ToString().Split(',', StringSplitOptions.RemoveEmptyEntries)) claims.Add(new Claim("team", t));
        if (Request.Headers["X-Test-Mfa"] == "1") { claims.Add(new Claim("amr", "pwd")); claims.Add(new Claim("amr", "mfa")); }
        var id = new ClaimsIdentity(claims, SchemeName, "name", "role");
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(id), SchemeName)));
    }
}

/// <summary>Користувач тестового запиту.</summary>
/// <param name="Id">Ідентифікатор (<c>sub</c>).</param>
/// <param name="Roles">Ролі.</param>
/// <param name="Teams">Команди.</param>
/// <param name="Mfa">Чи є <c>amr=mfa</c>.</param>
public sealed record TestUser(Guid Id, string[] Roles, Guid[] Teams, bool Mfa)
{
    /// <summary>Створює користувача з ролями; MFA вмикається автоматично для ролей, яким обов'язковий другий фактор.</summary>
    /// <param name="roles">Ролі.</param>
    public static TestUser With(params string[] roles) =>
        new(Guid.NewGuid(), roles, [], roles.Any(r => r is "Admin" or "Medical" or "Legal" or "Finance" or "SportingDirector"));

    /// <summary>Повертає копію з вказаними командами.</summary>
    /// <param name="teams">Команди.</param>
    public TestUser InTeams(params Guid[] teams) => this with { Teams = teams };

    /// <summary>Повертає копію без MFA.</summary>
    public TestUser WithoutMfa() => this with { Mfa = false };
}
