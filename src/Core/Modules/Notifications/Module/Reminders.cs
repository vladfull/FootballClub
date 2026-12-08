using System.Globalization;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Notifications.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace FootballClub.Core.Modules.Notifications;

/// <summary>Надіслане нагадування (<c>notifications.reminders</c>); унікальне за (вид, об'єкт, поріг, дата) — це й забезпечує ідемпотентність.</summary>
public sealed class Reminder
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Вид нагадування.</summary>
    public ReminderKind Kind { get; set; }
    /// <summary>Об'єкт нагадування (контракт, вікно).</summary>
    public Guid TargetId { get; set; }
    /// <summary>Поріг у днях до події, за яким створено нагадування.</summary>
    public int ThresholdDays { get; set; }
    /// <summary>Дата події (закінчення контракту, закриття вікна).</summary>
    public DateOnly DueDate { get; set; }
    /// <summary>Користувачі, яким доставлено сповіщення в кабінеті.</summary>
    public Guid[] Recipients { get; set; } = [];
    /// <summary>Адреси, на які доставлено листи.</summary>
    public string[] Emails { get; set; } = [];
    /// <summary>Створено.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Коли доставлено всім адресатам; <c>null</c> — ще не доставлено (повтор у наступному запуску).</summary>
    public DateTimeOffset? SentAt { get; set; }
}

/// <summary>Адресат нагадувань за роллю (<c>notifications.reminder_recipients</c>): кабінет (<see cref="UserId"/>) і/або email.</summary>
public sealed class ReminderRecipient
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Роль, нагадування якої отримує адресат.</summary>
    public string Role { get; set; } = "";
    /// <summary>Користувач Identity (сповіщення в кабінеті).</summary>
    public Guid? UserId { get; set; }
    /// <summary>Електронна пошта.</summary>
    public string? Email { get; set; }
}

/// <summary>Налаштування модуля (<c>notifications.reminder_settings</c>).</summary>
public sealed class ReminderSetting
{
    /// <summary>Ключ.</summary>
    public string Key { get; set; } = "";
    /// <summary>Значення.</summary>
    public string Value { get; set; } = "";
}

/// <summary>Налаштовані строки нагадувань, дні до події.</summary>
/// <param name="ContractDays">До закінчення контракту (за замовчуванням 180, 90, 30).</param>
/// <param name="TransferWindowDays">До закриття трансферного вікна (14, 3).</param>
/// <param name="RegistrationDays">До кінцевого строку реєстрації (14, 3).</param>
public sealed record ReminderSettingsDto(int[] ContractDays, int[] TransferWindowDays, int[] RegistrationDays);

/// <summary>Підсумок запуску нагадувань.</summary>
/// <param name="Created">Нових нагадувань.</param>
/// <param name="Delivered">Повністю доставлених.</param>
/// <param name="AlreadySent">Пропущено, бо вже надсилалось.</param>
/// <param name="NoRecipients">Без адресатів (повтор пізніше).</param>
/// <param name="Failed">З недоставленими листами (повтор пізніше).</param>
public sealed record ReminderRunResult(int Created, int Delivered, int AlreadySent, int NoRecipients, int Failed);

/// <summary>Нагадування у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Kind">Вид.</param>
/// <param name="TargetId">Об'єкт.</param>
/// <param name="ThresholdDays">Поріг.</param>
/// <param name="DueDate">Дата події.</param>
/// <param name="Users">Сповіщень у кабінеті.</param>
/// <param name="Emails">Листів.</param>
/// <param name="SentAt">Коли доставлено.</param>
public sealed record ReminderDto(Guid Id, ReminderKind Kind, Guid TargetId, int ThresholdDays, DateOnly DueDate, int Users, int Emails, DateTimeOffset? SentAt);

/// <summary>Тіло додавання адресата.</summary>
/// <param name="Role">Роль.</param>
/// <param name="UserId">Користувач.</param>
/// <param name="Email">Пошта.</param>
public sealed record RecipientRequest(string Role, Guid? UserId, string? Email);

/// <summary>Адресат у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Role">Роль.</param>
/// <param name="UserId">Користувач.</param>
/// <param name="Email">Пошта.</param>
public sealed record RecipientDto(Guid Id, string Role, Guid? UserId, string? Email);

/// <summary>Локалізовані тексти нагадувань (uk/en); мова листів — <c>Reminders:Language</c> (за замовчуванням <c>uk</c>).</summary>
public static class ReminderTexts
{
    /// <summary>Ключ локалізації заголовка сповіщення в кабінеті.</summary>
    /// <param name="kind">Вид.</param>
    public static string TitleKey(ReminderKind kind) => kind switch
    {
        ReminderKind.ContractExpiry => "notification.reminder.contract_expiry",
        ReminderKind.TransferDeadline => "notification.reminder.transfer_deadline",
        ReminderKind.RegistrationDeadline => "notification.reminder.registration_deadline",
        _ => "notification.reminder.checkup",
    };

    /// <summary>Тема й текст листа.</summary>
    /// <param name="kind">Вид.</param>
    /// <param name="lang">Мова (<c>uk</c> або <c>en</c>).</param>
    /// <param name="subject">Опис об'єкта.</param>
    /// <param name="due">Дата події.</param>
    /// <param name="days">Залишилось днів.</param>
    public static (string Subject, string Body) Email(ReminderKind kind, string lang, string subject, DateOnly due, int days)
    {
        var en = lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        var d = due.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var what = (kind, en) switch
        {
            (ReminderKind.ContractExpiry, false) => $"Спливає контракт: {subject}",
            (ReminderKind.ContractExpiry, true) => $"Contract expiring: {subject}",
            (ReminderKind.TransferDeadline, false) => $"Закривається трансферне вікно: {subject}",
            (ReminderKind.TransferDeadline, true) => $"Transfer window closing: {subject}",
            (ReminderKind.RegistrationDeadline, false) => $"Кінцевий строк реєстрації: {subject}",
            (ReminderKind.RegistrationDeadline, true) => $"Registration deadline: {subject}",
            (_, false) => $"Нагадування: {subject}",
            _ => $"Reminder: {subject}",
        };
        var body = en ? $"{what}\nDate: {d} (in {days} day(s))." : $"{what}\nДата: {d} (через {days} дн.).";
        return (what, body);
    }
}

/// <summary>Сервіс нагадувань: знаходить події в джерелах, створює нагадування за порогами й доставляє їх (кабінет + email); ідемпотентний.</summary>
internal sealed class ReminderService(NotificationsDbContext db, IEnumerable<IReminderSource> sources, INotificationSender inApp, IEmailSender email, ILogger<ReminderService> log, IConfiguration cfg)
{
    internal static readonly int[] DefaultContract = [180, 90, 30], DefaultWindow = [14, 3], DefaultRegistration = [14, 3];
    private const string ContractKey = "contract_days", WindowKey = "transfer_window_days", RegistrationKey = "registration_days";

    /// <summary>Поточні налаштовані строки.</summary>
    /// <param name="ct">Токен скасування.</param>
    public async Task<ReminderSettingsDto> GetSettingsAsync(CancellationToken ct)
    {
        var rows = await db.ReminderSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        int[] Parse(string key, int[] def) => rows.TryGetValue(key, out var v) ? v.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray() : def;
        return new(Parse(ContractKey, DefaultContract), Parse(WindowKey, DefaultWindow), Parse(RegistrationKey, DefaultRegistration));
    }

    /// <summary>Зберігає строки.</summary>
    /// <param name="s">Нові значення.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task SaveSettingsAsync(ReminderSettingsDto s, CancellationToken ct)
    {
        async Task Put(string key, int[] days)
        {
            var row = await db.ReminderSettings.FirstOrDefaultAsync(x => x.Key == key, ct);
            var val = string.Join(',', days.Distinct().OrderByDescending(x => x));
            if (row is null) db.ReminderSettings.Add(new ReminderSetting { Key = key, Value = val }); else row.Value = val;
        }
        await Put(ContractKey, s.ContractDays); await Put(WindowKey, s.TransferWindowDays); await Put(RegistrationKey, s.RegistrationDays);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Перевіряє строки: 1–10 унікальних значень від 1 до 730.</summary>
    /// <param name="s">Налаштування.</param>
    public static Error? Validate(ReminderSettingsDto s)
    {
        foreach (var d in new[] { s.ContractDays, s.TransferWindowDays, s.RegistrationDays })
            if (d is null || d.Length is 0 or > 10 || d.Any(x => x is < 1 or > 730) || d.Distinct().Count() != d.Length)
                return Error.Validation("notifications.reminders.days_invalid", "Кожен перелік строків — від 1 до 10 унікальних значень у діапазоні 1–730 днів");
        return null;
    }

    private static int[] ThresholdsFor(ReminderKind k, ReminderSettingsDto s) => k switch
    {
        ReminderKind.ContractExpiry => s.ContractDays, ReminderKind.TransferDeadline => s.TransferWindowDays, ReminderKind.RegistrationDeadline => s.RegistrationDays, _ => [],
    };

    /// <summary>Запускає перевірку на дату <paramref name="today"/>. Для події береться найвужчий поріг, що вже настав (напр. за 25 днів до кінця контракту — поріг 30), тож пропущені пороги не розсилаються пачкою.</summary>
    /// <param name="today">Поточна дата (UTC).</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<ReminderRunResult> RunAsync(DateOnly today, CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        var horizon = settings.ContractDays.Concat(settings.TransferWindowDays).Concat(settings.RegistrationDays).Max();
        var targets = new List<ReminderTarget>();
        foreach (var src in sources) targets.AddRange(await src.GetTargetsAsync(today, horizon, ct));
        var recipients = await db.ReminderRecipients.AsNoTracking().ToListAsync(ct);
        var lang = cfg["Reminders:Language"] ?? "uk";
        int created = 0, delivered = 0, already = 0, none = 0, failed = 0;

        foreach (var t in targets)
        {
            var days = t.DueDate.DayNumber - today.DayNumber;
            var th = ThresholdsFor(t.Kind, settings).Where(x => x >= days).DefaultIfEmpty(-1).Min();
            if (th < 0) continue;
            var r = await db.Reminders.FirstOrDefaultAsync(x => x.Kind == t.Kind && x.TargetId == t.TargetId && x.ThresholdDays == th && x.DueDate == t.DueDate, ct);
            if (r is { SentAt: not null }) { already++; continue; }
            if (r is null)
            {
                r = new Reminder { Kind = t.Kind, TargetId = t.TargetId, ThresholdDays = th, DueDate = t.DueDate };
                db.Reminders.Add(r);
                try { await db.SaveChangesAsync(ct); created++; }
                catch (DbUpdateException) { db.Entry(r).State = EntityState.Detached; already++; continue; }
            }
            var rcp = recipients.Where(x => t.RecipientRoles.Contains(x.Role)).ToList();
            if (rcp.Count == 0) { none++; continue; }

            var ok = true;
            var users = r.Recipients.ToList(); var mails = r.Emails.ToList();
            foreach (var u in rcp.Where(x => x.UserId is not null).Select(x => x.UserId!.Value).Distinct().Where(x => !users.Contains(x)))
            {
                try { await inApp.SendAsync(u, ReminderTexts.TitleKey(t.Kind), new { kind = t.Kind.ToString(), targetId = t.TargetId, subject = t.Subject, dueDate = t.DueDate, daysLeft = days }, ct); users.Add(u); }
                catch (Exception ex) { ok = false; log.LogWarning(ex, "Не вдалося створити сповіщення {Kind} для {User}", t.Kind, u); }
            }
            var (subj, body) = ReminderTexts.Email(t.Kind, lang, t.Subject, t.DueDate, days);
            foreach (var a in rcp.Where(x => !string.IsNullOrWhiteSpace(x.Email)).Select(x => x.Email!.Trim().ToLowerInvariant()).Distinct().Where(x => !mails.Contains(x)))
            {
                try { await email.SendAsync(a, subj, body, ct); mails.Add(a); }
                catch (Exception ex) { ok = false; log.LogWarning(ex, "Не вдалося надіслати нагадування {Kind} на {To}", t.Kind, LogMask.Mask(a)); }
            }
            r.Recipients = users.ToArray(); r.Emails = mails.ToArray();
            if (ok) { r.SentAt = DateTimeOffset.UtcNow; delivered++; } else failed++;
            await db.SaveChangesAsync(ct);
        }
        log.LogInformation("Нагадування: створено {Created}, доставлено {Delivered}, вже були {Already}, без адресатів {None}, збоїв {Failed}", created, delivered, already, none, failed);
        return new(created, delivered, already, none, failed);
    }
}

/// <summary>Фонова служба щоденних нагадувань: запускає <see cref="ReminderService"/> за інтервалом (<c>Reminders:IntervalMinutes</c>, 60); безпечна до повторів завдяки ідемпотентності.</summary>
/// <param name="sp">Кореневий провайдер.</param>
/// <param name="cfg">Конфігурація (<c>Reminders:WorkerEnabled</c>).</param>
/// <param name="log">Журнал.</param>
internal sealed class ReminderWorker(IServiceProvider sp, IConfiguration cfg, ILogger<ReminderWorker> log) : BackgroundService
{
    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!cfg.GetValue("Reminders:WorkerEnabled", true)) return;
        var interval = TimeSpan.FromMinutes(Math.Max(1, cfg.GetValue("Reminders:IntervalMinutes", 60)));
        try { await Task.Delay(TimeSpan.FromSeconds(cfg.GetValue("Reminders:StartDelaySeconds", 30)), stoppingToken); } catch (OperationCanceledException) { return; }
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = sp.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<ReminderService>().RunAsync(DateOnly.FromDateTime(DateTime.UtcNow), stoppingToken);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { log.LogError(ex, "Збій запуску нагадувань"); }
            try { await Task.Delay(interval, stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }
}

/// <summary>Адміністрування нагадувань (<c>/api/v1/admin/reminders</c>, лише Admin з MFA).</summary>
public static class ReminderEndpoints
{
    private static readonly string[] AllowedRoles = [Roles.Legal, Roles.SportingDirector, Roles.HR, Roles.Finance];

    /// <summary>Підключає ендпоїнти нагадувань.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapReminderEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/admin/reminders").RequireAuthorization(Policies.AdminOnly);

        g.MapGet("settings", async (ReminderService s, CancellationToken ct) => Results.Ok(await s.GetSettingsAsync(ct)));
        g.MapPut("settings", async (ReminderSettingsDto r, ReminderService s, CancellationToken ct) =>
        {
            if (ReminderService.Validate(r) is { } err) return ApiResults.Problem(err);
            await s.SaveSettingsAsync(r, ct);
            return Results.Ok(await s.GetSettingsAsync(ct));
        });

        g.MapGet("recipients", async (NotificationsDbContext db, CancellationToken ct) =>
            Results.Ok((await db.ReminderRecipients.AsNoTracking().OrderBy(x => x.Role).ThenBy(x => x.Email).ToListAsync(ct)).Select(x => new RecipientDto(x.Id, x.Role, x.UserId, x.Email)).ToList()));
        g.MapPost("recipients", async (RecipientRequest r, NotificationsDbContext db, CancellationToken ct) =>
        {
            if (!AllowedRoles.Contains(r.Role)) return ApiResults.Problem(Error.Validation("notifications.reminders.role_invalid", $"Роль має бути однією з: {string.Join(", ", AllowedRoles)}"));
            if (r.UserId is null && string.IsNullOrWhiteSpace(r.Email)) return ApiResults.Problem(Error.Validation("notifications.reminders.recipient_empty", "Потрібен userId або email"));
            if (r.Email is { Length: > 0 } && !System.Net.Mail.MailAddress.TryCreate(r.Email, out _)) return ApiResults.Problem(Error.Validation("notifications.reminders.email_invalid", "Некоректна адреса пошти"));
            var email = r.Email?.Trim().ToLowerInvariant();
            if (await db.ReminderRecipients.AnyAsync(x => x.Role == r.Role && x.UserId == r.UserId && x.Email == email, ct))
                return ApiResults.Problem(Error.Conflict("notifications.reminders.recipient_exists", "Такий адресат уже є"));
            var e = new ReminderRecipient { Role = r.Role, UserId = r.UserId, Email = email };
            db.ReminderRecipients.Add(e); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/admin/reminders/recipients/{e.Id}", new RecipientDto(e.Id, e.Role, e.UserId, e.Email));
        });
        g.MapDelete("recipients/{id:guid}", async (Guid id, NotificationsDbContext db, CancellationToken ct) =>
        {
            var e = await db.ReminderRecipients.FirstOrDefaultAsync(x => x.Id == id, ct);
            if (e is null) return ApiResults.Problem(Error.NotFound("notifications.reminders.recipient_not_found", "Адресата не знайдено"));
            db.ReminderRecipients.Remove(e); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapGet("", async (NotificationsDbContext db, int? limit, CancellationToken ct) =>
            Results.Ok((await db.Reminders.AsNoTracking().OrderByDescending(x => x.CreatedAt).Take(Math.Clamp(limit ?? 100, 1, 500)).ToListAsync(ct))
                .Select(x => new ReminderDto(x.Id, x.Kind, x.TargetId, x.ThresholdDays, x.DueDate, x.Recipients.Length, x.Emails.Length, x.SentAt)).ToList()));

        g.MapPost("run", async (ReminderService s, DateOnly? asOf, CancellationToken ct) =>
            Results.Ok(await s.RunAsync(asOf ?? DateOnly.FromDateTime(DateTime.UtcNow), ct)));
        return app;
    }
}

/// <summary>Демо-наповнення адресатів нагадувань (Seed:Demo): пошта <c>роль@demo.local</c>, як у демо-користувачів Identity.</summary>
public static class NotificationsDevSeeder
{
    /// <summary>Додає демо-адресатів, якщо їх ще немає.</summary>
    /// <param name="sp">Провайдер сервісів.</param>
    public static async Task SeedAsync(IServiceProvider sp)
    {
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
        if (await db.ReminderRecipients.AnyAsync()) return;
        foreach (var role in new[] { Roles.Legal, Roles.SportingDirector, Roles.HR, Roles.Finance })
            db.ReminderRecipients.Add(new ReminderRecipient { Role = role, Email = $"{role.ToLowerInvariant()}@demo.local" });
        await db.SaveChangesAsync();
    }
}
