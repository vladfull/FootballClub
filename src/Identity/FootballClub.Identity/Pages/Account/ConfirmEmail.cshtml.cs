using FootballClub.Identity.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FootballClub.Identity.Pages.Account;

/// <summary>Підтвердження email за посиланням з листа.</summary>
/// <param name="um">Менеджер користувачів.</param>
public class ConfirmEmailModel(UserManager<ApplicationUser> um) : PageModel
{
    /// <summary>Результат для показу.</summary>
    public string Message { get; set; } = "";

    /// <summary>Підтверджує email.</summary>
    /// <param name="userId">Користувач.</param>
    /// <param name="token">Токен підтвердження.</param>
    public async Task<IActionResult> OnGetAsync(string? userId, string? token)
    {
        var user = userId is null ? null : await um.FindByIdAsync(userId);
        var ok = user is not null && token is not null && (await um.ConfirmEmailAsync(user, token)).Succeeded;
        Message = ok ? "Email підтверджено. Можете повернутися до порталу." : "Посилання недійсне або застаріле.";
        return Page();
    }
}
