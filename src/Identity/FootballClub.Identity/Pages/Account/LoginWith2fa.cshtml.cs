using FootballClub.Identity.Data;
using FootballClub.Identity.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FootballClub.Identity.Pages.Account;

/// <summary>Сторінка введення TOTP-коду після пароля.</summary>
[StaleFormRedirect]
public class LoginWith2faModel(SignInManager<ApplicationUser> sm, LoginAuditor audit) : PageModel
{
    /// <summary>Введений код автентифікатора.</summary>
    [BindProperty] public string Code { get; set; } = "";
    /// <summary>Адреса повернення після входу.</summary>
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    /// <summary>Повідомлення про помилку.</summary>
    public string? Error { get; set; }

    /// <summary>Без стану після пароля (cookie зникла чи прострочена) повертає на вхід.</summary>
    public async Task<IActionResult> OnGetAsync() =>
        await sm.GetTwoFactorAuthenticationUserAsync() is null ? Expired() : Page();

    private RedirectToPageResult Expired() => RedirectToPage("Login", new { expired = true, ReturnUrl = ReturnUrls.Clean(ReturnUrl) });

    /// <summary>Перевіряє TOTP-код; після успіху cookie містить <c>amr=mfa</c>.</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        var user = await sm.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return Expired();
        if (string.IsNullOrWhiteSpace(Code)) { Error = "Введіть код"; return Page(); }
        var res = await sm.TwoFactorAuthenticatorSignInAsync(Code.Replace(" ", ""), false, false);
        if (res.Succeeded)
        {
            await audit.WriteAsync(user, user.UserName!, true, "mfa_ok");
            return ReturnUrls.Go(this, ReturnUrl);
        }
        await audit.WriteAsync(user, user.UserName!, false, res.IsLockedOut ? "locked_out" : "bad_totp");
        Error = res.IsLockedOut ? "Обліковий запис заблоковано" : "Невірний код"; return Page();
    }
}
