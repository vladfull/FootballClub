using System.Net.Mail;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace FootballClub.BuildingBlocks.Web;

/// <summary>Надсилання електронних листів (локально — Mailpit).</summary>
public interface IEmailSender
{
    /// <summary>Надсилає лист; кидає виняток, якщо SMTP недоступний (виклик сам вирішує, чи повторювати).</summary>
    /// <param name="to">Одержувач.</param>
    /// <param name="subject">Тема.</param>
    /// <param name="body">Текст.</param>
    /// <param name="ct">Токен скасування.</param>
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

/// <summary>Надсилання SMS; постачальник — фейковий.</summary>
public interface ISmsSender
{
    /// <summary>Надсилає SMS.</summary>
    /// <param name="phone">Номер одержувача.</param>
    /// <param name="text">Текст.</param>
    /// <param name="ct">Токен скасування.</param>
    Task SendAsync(string phone, string text, CancellationToken ct = default);
}

/// <summary>Реалізація <see cref="IEmailSender"/> через SMTP (<c>Smtp:Host</c>, <c>Smtp:Port</c>, <c>Smtp:From</c>).</summary>
/// <param name="cfg">Конфігурація.</param>
public sealed class SmtpEmailSender(IConfiguration cfg) : IEmailSender
{
    /// <inheritdoc />
    public async Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        var host = cfg["Smtp:Host"];
        if (string.IsNullOrEmpty(host)) throw new InvalidOperationException("Smtp:Host не налаштовано");
        using var client = new SmtpClient(host, cfg.GetValue("Smtp:Port", 25)) { EnableSsl = cfg.GetValue("Smtp:EnableSsl", false) };
            if (cfg["Smtp:User"] is { Length: > 0 } user) client.Credentials = new System.Net.NetworkCredential(user, cfg["Smtp:Password"]);
        using var msg = new MailMessage(cfg["Smtp:From"] ?? "noreply@footballclub.local", to, subject, body) { IsBodyHtml = body.TrimStart().StartsWith("<html", StringComparison.OrdinalIgnoreCase) };
        await client.SendMailAsync(msg, ct);
    }
}

/// <summary>Фейкова відправка SMS: пише повідомлення в журнал.</summary>
/// <param name="log">Журнал.</param>
public sealed class LogSmsSender(ILogger<LogSmsSender> log) : ISmsSender
{
    /// <inheritdoc />
    public Task SendAsync(string phone, string text, CancellationToken ct = default)
    {
        log.LogInformation("SMS (заглушка) на {Phone}, {Length} символів", LogMask.Mask(phone), text.Length);
        return Task.CompletedTask;
    }
}

/// <summary>Реєстрація каналів зв'язку.</summary>
public static class ChannelExtensions
{
    /// <summary>Підключає SMTP-пошту й фейкові SMS (реєстрації можна замінити в тестах).</summary>
    /// <param name="services">Колекція сервісів.</param>
    public static IServiceCollection AddMessageChannels(this IServiceCollection services)
    {
        services.TryAddSingleton<IEmailSender, SmtpEmailSender>();
        services.TryAddSingleton<ISmsSender, LogSmsSender>();
        return services;
    }
}
