using System.Net.Mail;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Identity.Data;
using Microsoft.AspNetCore.Identity;

namespace FootballClub.Identity.Services;

/// <summary>Надсилання листів через SMTP (локально Mailpit).</summary>
/// <param name="cfg">Конфігурація (<c>Smtp:Host</c>, <c>Smtp:Port</c>, <c>Smtp:From</c>).</param>
/// <param name="log">Журнал.</param>
public class EmailSender(IConfiguration cfg, ILogger<EmailSender> log)
{
    /// <summary>Надсилає лист; помилки лише логуються (сповіщення не повинні ламати основну дію).</summary>
    /// <param name="to">Одержувач.</param>
    /// <param name="subject">Тема.</param>
    /// <param name="body">Текст.</param>
    public async Task SendAsync(string to, string subject, string body)
    {
        var host = cfg["Smtp:Host"];
        if (string.IsNullOrEmpty(host)) return;
        try
        {
            using var client = new SmtpClient(host, cfg.GetValue("Smtp:Port", 25)) { EnableSsl = cfg.GetValue("Smtp:EnableSsl", false) };
            if (cfg["Smtp:User"] is { Length: > 0 } user) client.Credentials = new System.Net.NetworkCredential(user, cfg["Smtp:Password"]);
            using var msg = new MailMessage(cfg["Smtp:From"] ?? "noreply@footballclub.local", to, subject, body);
            await client.SendMailAsync(msg);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Не вдалося надіслати лист на {To}", LogMask.Mask(to));
        }
    }
}

/// <summary>Сповіщення адміністраторів про події безпеки (блокування облікового запису).</summary>
/// <param name="users">Менеджер користувачів.</param>
/// <param name="email">Відправник листів.</param>
public class AdminNotifier(UserManager<ApplicationUser> users, EmailSender email)
{
    /// <summary>Повідомляє всім користувачам з роллю Admin, що обліковий запис заблоковано.</summary>
    /// <param name="locked">Заблокований користувач.</param>
    /// <param name="until">Час, до якого діє блокування.</param>
    public async Task NotifyLockoutAsync(ApplicationUser locked, DateTimeOffset? until)
    {
        foreach (var admin in await users.GetUsersInRoleAsync(Roles.Admin))
            if (!string.IsNullOrEmpty(admin.Email))
                await email.SendAsync(admin.Email, $"Заблоковано обліковий запис {locked.UserName}",
                    $"Обліковий запис {locked.UserName} заблоковано після невдалих спроб входу" + (until is null ? "." : $" до {until:u}."));
    }
}
