using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;

namespace FootballClub.Identity.Services;

/// <summary>Очищення адреси повернення після входу: сторінки <c>/Account/*</c> не можуть бути пунктом призначення.</summary>
public static class ReturnUrls
{
    /// <summary>
    /// Повертає локальну адресу повернення. Якщо вона вказує на сторінку входу чи налаштування TOTP
    /// (наприклад, після повторного надсилання форми <c>Setup2fa</c> без cookie), бере вкладений <c>ReturnUrl</c>; інакше — <c>null</c>.
    /// </summary>
    /// <param name="url">Вхідна адреса.</param>
    public static string? Clean(string? url)
    {
        for (var i = 0; i < 5 && !string.IsNullOrEmpty(url) && url.StartsWith("/Account/", StringComparison.OrdinalIgnoreCase); i++)
        {
            var q = url.IndexOf('?');
            url = q < 0 ? null : QueryHelpers.ParseQuery(url[q..]).TryGetValue("ReturnUrl", out var v) ? v.ToString() : null;
        }
        return url is { Length: > 0 } && url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\") ? url : null;
    }

    /// <summary>Переспрямовує на очищену адресу або, якщо її немає, на застосунок за замовчуванням (<c>Ui:DefaultReturn</c>).</summary>
    /// <param name="page">Сторінка.</param>
    /// <param name="url">Адреса повернення із запиту.</param>
    public static IActionResult Go(PageModel page, string? url)
    {
        if (Clean(url) is { } local) return page.LocalRedirect(local);
        var fallback = page.HttpContext.RequestServices.GetRequiredService<IConfiguration>()["Ui:DefaultReturn"];
        return string.IsNullOrEmpty(fallback) ? page.LocalRedirect("/") : new RedirectResult(fallback);
    }
}
