using System.Text.Encodings.Web;
using FootballClub.Identity.Data;
using FootballClub.Identity.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FootballClub.Identity.Pages.Account;

/// <summary>Примусове налаштування TOTP для ролей, яким обов'язковий другий фактор.</summary>
[Authorize]
[StaleFormRedirect]
public class Setup2faModel(UserManager<ApplicationUser> um, SignInManager<ApplicationUser> sm) : PageModel
{
    /// <summary>Код підтвердження з автентифікатора.</summary>
    [BindProperty] public string Code { get; set; } = "";
    /// <summary>Адреса повернення після входу.</summary>
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    /// <summary>Спільний ключ TOTP.</summary>
    public string? Key { get; set; }
    /// <summary>URI <c>otpauth://</c> для застосунку-автентифікатора.</summary>
    public string? Uri { get; set; }
    /// <summary>Повідомлення про помилку.</summary>
    public string? Error { get; set; }
    /// <summary>Коди відновлення, показані після ввімкнення TOTP.</summary>
    public IEnumerable<string>? Recovery { get; set; }

    private async Task LoadAsync(ApplicationUser u)
    {
        if (string.IsNullOrEmpty(await um.GetAuthenticatorKeyAsync(u))) await um.ResetAuthenticatorKeyAsync(u);
        Key = await um.GetAuthenticatorKeyAsync(u);
        Uri = $"otpauth://totp/FootballClub:{UrlEncoder.Default.Encode(u.Email!)}?secret={Key}&issuer=FootballClub";
    }

    /// <summary>Показує ключ для налаштування автентифікатора.</summary>
    public async Task<IActionResult> OnGetAsync()
    {
        var u = await um.GetUserAsync(User);
        if (u is null) return RedirectToPage("Login", new { expired = true, ReturnUrl = ReturnUrls.Clean(ReturnUrl) });
        if (u.TwoFactorEnabled)
        {
            await sm.SignOutAsync();
            return RedirectToPage("Login", new { ReturnUrl = ReturnUrls.Clean(ReturnUrl) });
        }
        await LoadAsync(u);
        return Page();
    }

    /// <summary>Підтверджує код, вмикає TOTP і генерує коди відновлення.</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        var u = await um.GetUserAsync(User);
        if (u is null) return RedirectToPage("Login", new { expired = true, ReturnUrl = ReturnUrls.Clean(ReturnUrl) });
        if (u.TwoFactorEnabled) return RedirectToPage("Login", new { ReturnUrl = ReturnUrls.Clean(ReturnUrl) });
        await LoadAsync(u);
        ReturnUrl = ReturnUrls.Clean(ReturnUrl);
        var ok = await um.VerifyTwoFactorTokenAsync(u, um.Options.Tokens.AuthenticatorTokenProvider, (Code ?? "").Replace(" ", ""));
        if (!ok) { Error = "Невірний код"; return Page(); }
        await um.SetTwoFactorEnabledAsync(u, true);
        Recovery = await um.GenerateNewTwoFactorRecoveryCodesAsync(u, 10);
        await sm.SignOutAsync();
        return Page();
    }
}
