using System.Net;
using System.Text.RegularExpressions;
using Xunit;

namespace FootballClub.Identity.IntegrationTests;

/// <summary>Налаштування TOTP для ролі з обов'язковим MFA і наступний вхід (регресія: повторне відкриття Setup2fa після коду).</summary>
[Collection(IdentityCollection.Name)]
public sealed class MfaSetupFlowTests(IdentityFactory f)
{
    private const string Authorize =
        "/connect/authorize?client_id=staff-web&redirect_uri=http%3A%2F%2Flocalhost%3A5173%2Fcallback&response_type=code&state=x&scope=openid%20profile%20roles%20core.api" +
        "&code_challenge=E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM&code_challenge_method=S256";

    private static string Token(string page) => Regex.Match(page, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;

    private static FormUrlEncodedContent Form(string page, params (string, string)[] kv) =>
        new(kv.Select(x => new KeyValuePair<string, string>(x.Item1, x.Item2)).Append(new("__RequestVerificationToken", Token(page))));

    private static async Task<(HttpResponseMessage Resp, string Url)> LoginPasswordAsync(HttpClient http, string email, string loginUrl)
    {
        var page = await http.GetStringAsync(loginUrl);
        var ret = WebUtility.HtmlDecode(Regex.Match(page, "name=\"ReturnUrl\" value=\"([^\"]*)\"").Groups[1].Value);
        var r = await http.PostAsync(loginUrl, Form(page, ("Input.Login", email), ("Input.Password", IdentityFactory.DemoPassword), ("ReturnUrl", ret)));
        return (r, r.Headers.Location?.ToString() ?? "");
    }

    [Fact]
    public async Task Setup_then_login_completes_and_setup_page_is_not_shown_again()
    {
        const string email = "finance@demo.local";
        var http = f.Browser();

        var loginUrl = (await http.GetAsync(Authorize)).Headers.Location!.ToString();
        var (r, next) = await LoginPasswordAsync(http, email, loginUrl);
        Assert.Contains("Setup2fa", next);
        var setupPage = await http.GetStringAsync(next);
        var key = Regex.Match(setupPage, "<b>([A-Z2-7 ]+)</b>").Groups[1].Value.Replace(" ", "");

        var done = await http.PostAsync(next, Form(setupPage, ("Code", IdentityFactory.Totp(key)), ("ReturnUrl", Regex.Match(next, "ReturnUrl=(.*)").Groups[1].Value)));
        var donePage = await done.Content.ReadAsStringAsync();
        Assert.Contains("TOTP увімкнено", donePage);
        Assert.Contains("Продовжити", donePage);
        Assert.DoesNotContain("name=\"Code\"", donePage);

        var again = await http.PostAsync(next, Form(setupPage, ("Code", IdentityFactory.Totp(key))));
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        var staleLogin = again.Headers.Location!.ToString();
        Assert.Contains("Login", staleLogin);

        (r, next) = await LoginPasswordAsync(http, email, staleLogin);
        Assert.Contains("LoginWith2fa", next);
        var codePage = await http.GetStringAsync(next);
        r = await http.PostAsync(next, Form(codePage, ("Code", IdentityFactory.Totp(key)), ("ReturnUrl", "")));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.DoesNotContain("Setup2fa", r.Headers.Location!.ToString());

        var empty = f.Browser();
        var emptyLogin = (await empty.GetAsync(Authorize)).Headers.Location!.ToString();
        var (_, codeUrl) = await LoginPasswordAsync(empty, email, emptyLogin);
        var emptyResp = await empty.PostAsync(codeUrl, Form(await empty.GetStringAsync(codeUrl), ("Code", ""), ("ReturnUrl", "")));
        Assert.Equal(HttpStatusCode.OK, emptyResp.StatusCode);
        Assert.Contains("name=\"Code\"", await emptyResp.Content.ReadAsStringAsync());

        await f.RegisterTotpKeyAsync(email, key);
        var t = await f.LoginAsync(email);
        Assert.NotNull(t);
        Assert.Contains("mfa", t!.Claims.GetProperty("amr").EnumerateArray().Select(x => x.GetString()));
    }

    [Theory]
    [InlineData("/Account/LoginWith2fa")]
    [InlineData("/Account/Login")]
    public async Task Stale_form_redirects_to_login_with_message(string path)
    {
        var http = f.Browser();
        var r = await http.PostAsync(path, new FormUrlEncodedContent(new Dictionary<string, string> { ["Code"] = "123456", ["__RequestVerificationToken"] = "stale" }));
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("expired=True", r.Headers.Location!.ToString());
        var page = WebUtility.HtmlDecode(await http.GetStringAsync(r.Headers.Location!.ToString()));
        Assert.Contains("Сторінка входу застаріла", page);
    }

    [Fact]
    public async Task Code_page_without_two_factor_state_redirects_to_login()
    {
        var r = await f.Browser().GetAsync("/Account/LoginWith2fa");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Contains("expired=True", r.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Clean_strips_account_pages_from_return_url()
    {
        const string inner = "/connect/authorize?client_id=staff-web&state=x";
        Assert.Equal(inner, FootballClub.Identity.Services.ReturnUrls.Clean("/Account/Setup2fa?ReturnUrl=" + Uri.EscapeDataString(inner)));
        Assert.Null(FootballClub.Identity.Services.ReturnUrls.Clean("/Account/Setup2fa"));
        Assert.Null(FootballClub.Identity.Services.ReturnUrls.Clean("//evil.example/x"));
        Assert.Equal(inner, FootballClub.Identity.Services.ReturnUrls.Clean(inner));
    }
}
