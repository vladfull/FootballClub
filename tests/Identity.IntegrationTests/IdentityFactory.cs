using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using FootballClub.Identity.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace FootballClub.Identity.IntegrationTests;

/// <summary>Піднімає PostgreSQL (Testcontainers) і Identity у Development: міграції, ролі, демо-користувачі й OIDC-клієнти створює Seeder.</summary>
public sealed class IdentityFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Пароль демо-користувачів.</summary>
    public const string DemoPassword = "Demo-password-2026";
    private readonly PostgreSqlContainer _pg = new PostgreSqlBuilder().WithImage("postgres:17").WithDatabase("identity").Build();
    private readonly Dictionary<string, string> _totpKeys = [];

    /// <inheritdoc />
    public async Task InitializeAsync()
    {
        await _pg.StartAsync();
        Environment.SetEnvironmentVariable("ConnectionStrings__Identity", _pg.GetConnectionString());
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
        _ = Server;
    }

    /// <inheritdoc />
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Development");

    /// <inheritdoc />
    async Task IAsyncLifetime.DisposeAsync() { await _pg.DisposeAsync(); await base.DisposeAsync(); }

    /// <summary>Клієнт без автоматичних переадресацій, але з cookie — для покрокового проходження OIDC-входу.</summary>
    public HttpClient Browser() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>Вмикає TOTP для користувача безпосередньо в БД (як після Setup2fa) і запам'ятовує ключ.</summary>
    public async Task EnableTotpAsync(string email)
    {
        using var scope = Services.CreateScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var u = (await um.FindByEmailAsync(email))!;
        await um.ResetAuthenticatorKeyAsync(u);
        _totpKeys[email] = (await um.GetAuthenticatorKeyAsync(u))!;
        await um.SetTwoFactorEnabledAsync(u, true);
    }

    /// <summary>Запам'ятовує ключ TOTP, налаштований через сторінку Setup2fa, для подальших входів.</summary>
    public Task RegisterTotpKeyAsync(string email, string key) { _totpKeys[email] = key; return Task.CompletedTask; }

    /// <summary>Виконує дію з контекстом БД Identity.</summary>
    public async Task<T> WithDbAsync<T>(Func<IdentityDb, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<IdentityDb>());
    }

    /// <summary>Результат успішного входу.</summary>
    public sealed record Tokens(string Access, string? Refresh, JsonElement Claims, string? IdToken = null, HttpClient? Session = null);

    /// <summary>Повний вхід authorization code + PKCE, включно з кодом TOTP, якщо його запитано. Повертає <c>null</c>, якщо вхід відхилено.</summary>
    public async Task<Tokens?> LoginAsync(string email, string password = DemoPassword)
    {
        var http = Browser();
        var verifier = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var challenge = Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        const string redirect = "http://localhost:5173/callback";
        var authorize = "/connect/authorize?" + string.Join('&', new Dictionary<string, string>
        {
            ["client_id"] = "staff-web", ["redirect_uri"] = redirect, ["response_type"] = "code", ["state"] = "x",
            ["scope"] = "openid profile email roles core.api offline_access", ["code_challenge"] = challenge, ["code_challenge_method"] = "S256"
        }.Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value)}"));

        var r = await http.GetAsync(authorize);
        var loginUrl = r.Headers.Location!.ToString();
        var page = await http.GetStringAsync(loginUrl);
        var returnUrl = WebUtility.HtmlDecode(Regex.Match(page, "name=\"ReturnUrl\" value=\"([^\"]*)\"").Groups[1].Value);
        r = await http.PostAsync(loginUrl, Form(page, ("Input.Login", email), ("Input.Password", password), ("ReturnUrl", returnUrl)));
        if (r.StatusCode != HttpStatusCode.Redirect) return null;

        var next = r.Headers.Location!.ToString();
        if (next.Contains("2fa", StringComparison.OrdinalIgnoreCase) && !next.Contains("Setup", StringComparison.OrdinalIgnoreCase))
        {
            page = await http.GetStringAsync(next);
            r = await http.PostAsync(next, Form(page, ("Code", Totp(_totpKeys[email])), ("ReturnUrl", returnUrl)));
            if (r.StatusCode != HttpStatusCode.Redirect) return null;
            next = r.Headers.Location!.ToString();
        }
        else if (next.Contains("Setup2fa")) return null;

        r = await http.GetAsync(next);
        if (r.StatusCode != HttpStatusCode.Redirect || !r.Headers.Location!.ToString().Contains("code=")) return null;
        var code = System.Web.HttpUtility.ParseQueryString(r.Headers.Location!.Query)["code"]!;
        r = await http.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirect, ["client_id"] = "staff-web", ["code_verifier"] = verifier
        }));
        r.EnsureSuccessStatusCode();
        return ParseTokens(await r.Content.ReadFromJsonAsync<JsonElement>()) with { Session = http };
    }

    /// <summary>Оновлює токен за refresh-токеном; <c>null</c>, якщо сервер відмовив.</summary>
    public async Task<Tokens?> RefreshAsync(string refresh)
    {
        var r = await CreateClient().PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = "staff-web" }));
        return r.IsSuccessStatusCode ? ParseTokens(await r.Content.ReadFromJsonAsync<JsonElement>()) : null;
    }

    /// <summary>HTTP-клієнт з bearer-токеном.</summary>
    public HttpClient Api(string accessToken)
    {
        var c = CreateClient();
        c.DefaultRequestHeaders.Authorization = new("Bearer", accessToken);
        return c;
    }

    private static Tokens ParseTokens(JsonElement t)
    {
        var access = t.GetProperty("access_token").GetString()!;
        var payload = access.Split('.')[1].Replace('-', '+').Replace('_', '/');
        payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
        var claims = JsonDocument.Parse(Convert.FromBase64String(payload)).RootElement.Clone();
        return new Tokens(access, t.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null, claims,
            t.TryGetProperty("id_token", out var it) ? it.GetString() : null);
    }

    private static FormUrlEncodedContent Form(string page, params (string, string)[] fields)
    {
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        return new(fields.Select(f => new KeyValuePair<string, string>(f.Item1, f.Item2)).Append(new("__RequestVerificationToken", token)));
    }

    /// <summary>Поточний TOTP-код (RFC 6238, SHA-1, 6 цифр, крок 30 с).</summary>
    public static string Totp(string base32Key)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var bits = string.Concat(base32Key.ToUpperInvariant().TrimEnd('=').Select(c => Convert.ToString(alphabet.IndexOf(c), 2).PadLeft(5, '0')));
        var key = Enumerable.Range(0, bits.Length / 8).Select(i => Convert.ToByte(bits.Substring(i * 8, 8), 2)).ToArray();
        var counter = BitConverter.GetBytes(DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var h = HMACSHA1.HashData(key, counter);
        var o = h[^1] & 0xF;
        var v = ((h[o] & 0x7F) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
        return (v % 1_000_000).ToString("D6");
    }
}

/// <summary>Колекція: один екземпляр Identity і бази на всі тести.</summary>
[CollectionDefinition(Name)]
public sealed class IdentityCollection : ICollectionFixture<IdentityFactory>
{
    /// <summary>Назва колекції.</summary>
    public const string Name = "identity";
}
