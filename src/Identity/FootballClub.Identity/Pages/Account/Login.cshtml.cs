using FootballClub.Identity.Data;
using FootballClub.Identity.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FootballClub.Identity.Pages.Account;

/// <summary>Сторінка входу за логіном і паролем.</summary>
[StaleFormRedirect]
public class LoginModel(SignInManager<ApplicationUser> sm, UserManager<ApplicationUser> um, LoginAuditor audit, AdminNotifier notifier) : PageModel
{
    /// <summary>Поля форми входу.</summary>
    public class InputModel
    {
        /// <summary>Логін або email.</summary>
        public string Login { get; set; } = "";
        /// <summary>Пароль.</summary>
        public string Password { get; set; } = "";
    }

    /// <summary>Дані форми.</summary>
    [BindProperty] public InputModel Input { get; set; } = new();
    /// <summary>Адреса повернення після входу.</summary>
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    /// <summary>Чи повернуто сюди через застарілу сторінку входу.</summary>
    [BindProperty(SupportsGet = true)] public bool Expired { get; set; }
    /// <summary>Пояснення про застарілу сторінку мовою браузера (uk або en).</summary>
    public string ExpiredMessage => Request.Headers.AcceptLanguage.ToString().StartsWith("en", StringComparison.OrdinalIgnoreCase)
        ? "The sign-in page expired. Please sign in again."
        : "Сторінка входу застаріла. Увійдіть ще раз.";
    /// <summary>Повідомлення про помилку.</summary>
    public string? Error { get; set; }

    /// <summary>Перевіряє пароль, застосовує блокування (5 спроб → 15 хв) і веде журнал входів.</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        var user = await um.FindByNameAsync(Input.Login) ?? await um.FindByEmailAsync(Input.Login);
        if (user is null || !user.IsActive)
        {
            await audit.WriteAsync(null, Input.Login, false, "unknown_user");
            Error = "Невірний логін або пароль"; return Page();
        }
        var res = await sm.PasswordSignInAsync(user, Input.Password, isPersistent: false, lockoutOnFailure: true);
        if (res.IsLockedOut)
        {
            await audit.WriteAsync(user, Input.Login, false, "locked_out");
            await notifier.NotifyLockoutAsync(user, user.LockoutEnd);
            Error = "Обліковий запис заблоковано на 15 хвилин"; return Page();
        }
        if (res.RequiresTwoFactor)
        {
            await audit.WriteAsync(user, Input.Login, true, "password_ok_2fa_pending");
            return RedirectToPage("LoginWith2fa", new { ReturnUrl = ReturnUrls.Clean(ReturnUrl) });
        }
        if (res.Succeeded)
        {
            var roles = await um.GetRolesAsync(user);
            if (MfaPolicy.IsRequired(roles))
            {
                await audit.WriteAsync(user, Input.Login, true, "mfa_setup_required");
                return RedirectToPage("Setup2fa", new { ReturnUrl = ReturnUrls.Clean(ReturnUrl) });
            }
            await audit.WriteAsync(user, Input.Login, true);
            return ReturnUrls.Go(this, ReturnUrl);
        }
        await audit.WriteAsync(user, Input.Login, false, "bad_password");
        Error = "Невірний логін або пароль"; return Page();
    }
}
