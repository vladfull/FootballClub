using FootballClub.Identity.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FootballClub.Identity.Pages.Account;

/// <summary>
/// Форма із застарілим antiforgery-токеном (наприклад, після перезапуску Identity) не дає порожню сторінку 400,
/// а веде на вхід із поясненням. Сам запит, як і раніше, не виконується.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class StaleFormRedirectAttribute : Attribute, IAlwaysRunResultFilter
{
    /// <summary>Замінює відмову antiforgery перенаправленням на сторінку входу.</summary>
    /// <param name="context">Контекст результату.</param>
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not IAntiforgeryValidationFailedResult) return;
        var request = context.HttpContext.Request;
        var returnUrl = request.HasFormContentType ? request.Form["ReturnUrl"].ToString() : "";
        if (returnUrl.Length == 0) returnUrl = request.Query["ReturnUrl"].ToString();
        context.Result = new RedirectToPageResult("/Account/Login", new { expired = true, ReturnUrl = ReturnUrls.Clean(returnUrl) });
    }

    /// <summary>Після виконання результату дій не потрібно.</summary>
    /// <param name="context">Контекст результату.</param>
    public void OnResultExecuted(ResultExecutedContext context) { }
}
