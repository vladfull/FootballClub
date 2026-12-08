using System.Net;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Identity.Data;
using FootballClub.Identity.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FootballClub.Identity.Pages.Account;

/// <summary>Самореєстрація вболівальника: створює обліковий запис з роллю Fan і надсилає лист підтвердження.</summary>
/// <param name="um">Менеджер користувачів.</param>
/// <param name="sm">Менеджер входу.</param>
/// <param name="email">Відправник листів.</param>
public class RegisterModel(UserManager<ApplicationUser> um, SignInManager<ApplicationUser> sm, EmailSender email) : PageModel
{
    /// <summary>Поля форми.</summary>
    public class InputModel
    {
        /// <summary>Email (він же логін).</summary>
        public string Email { get; set; } = "";
        /// <summary>Пароль.</summary>
        public string Password { get; set; } = "";
    }

    /// <summary>Дані форми.</summary>
    [BindProperty] public InputModel Input { get; set; } = new();
    /// <summary>Адреса повернення після входу.</summary>
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    /// <summary>Повідомлення про помилку.</summary>
    public string? Error { get; set; }

    /// <summary>Створює користувача з роллю Fan, надсилає лист підтвердження й одразу виконує вхід
    /// (спрощене підтвердження email: вхід не блокується до підтвердження, див. assumptions.md).</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        var addr = (Input.Email ?? "").Trim();
        if (!System.Net.Mail.MailAddress.TryCreate(addr, out _)) { Error = "Некоректний email"; return Page(); }
        var user = new ApplicationUser { UserName = addr, Email = addr, Locale = "uk" };
        var res = await um.CreateAsync(user, Input.Password ?? "");
        if (!res.Succeeded)
        {
            Error = res.Errors.Any(e => e.Code is "DuplicateUserName" or "DuplicateEmail")
                ? "Обліковий запис з таким email уже існує" : string.Join("; ", res.Errors.Select(e => e.Description));
            return Page();
        }
        await um.AddToRoleAsync(user, Roles.Fan);
        var token = await um.GenerateEmailConfirmationTokenAsync(user);
        var link = $"{Request.Scheme}://{Request.Host}/Account/ConfirmEmail?userId={user.Id}&token={Uri.EscapeDataString(token)}";
        await email.SendAsync(addr, "Підтвердіть email", $"Для підтвердження email відкрийте посилання: {link}");
        await sm.SignInAsync(user, isPersistent: false);
        return ReturnUrls.Go(this, ReturnUrl);
    }
}
