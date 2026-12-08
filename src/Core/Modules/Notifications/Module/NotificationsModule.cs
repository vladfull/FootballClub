using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Text.Json;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Notifications.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.Core.Modules.Notifications;

/// <summary>Внутрішнє сповіщення кабінету (<c>notifications.user_notifications</c>).</summary>
public sealed class UserNotification
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Одержувач.</summary>
    public Guid UserId { get; set; }
    /// <summary>Ключ локалізації заголовка.</summary>
    public string TitleKey { get; set; } = "";
    /// <summary>JSON-дані для підстановки.</summary>
    public string Payload { get; set; } = "{}";
    /// <summary>Момент створення.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Момент прочитання.</summary>
    public DateTimeOffset? ReadAt { get; set; }
}

/// <summary>Контекст EF Core модуля Notifications; працює лише зі своєю схемою.</summary>
/// <param name="options">Параметри контексту.</param>
internal sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    /// <summary>Сповіщення користувачів.</summary>
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();

    /// <summary>Нагадування.</summary>
    public DbSet<Reminder> Reminders => Set<Reminder>();
    /// <summary>Адресати нагадувань за ролями.</summary>
    public DbSet<ReminderRecipient> ReminderRecipients => Set<ReminderRecipient>();
    /// <summary>Налаштування нагадувань.</summary>
    public DbSet<ReminderSetting> ReminderSettings => Set<ReminderSetting>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.HasDefaultSchema(NotificationsModuleInfo.Schema);
        b.Entity<Reminder>(e =>
        {
            e.ToTable("reminders"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(30);
            e.HasIndex(x => new { x.Kind, x.TargetId, x.ThresholdDays, x.DueDate }).IsUnique();
        });
        b.Entity<ReminderRecipient>(e => { e.ToTable("reminder_recipients"); e.HasKey(x => x.Id); e.Property(x => x.Id).ValueGeneratedNever(); e.Property(x => x.Role).HasMaxLength(30); e.HasIndex(x => x.Role); });
        b.Entity<ReminderSetting>(e => { e.ToTable("reminder_settings"); e.HasKey(x => x.Key); });
        b.Entity<UserNotification>(e =>
        {
            e.ToTable("user_notifications");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Payload).HasColumnType("jsonb");
            e.HasIndex(x => new { x.UserId, x.CreatedAt });
        });
        b.UseSnakeCaseColumns();
    }
}

/// <summary>Реалізація <see cref="INotificationSender"/>: запис у <c>user_notifications</c>.</summary>
/// <param name="db">Контекст модуля.</param>
/// <param name="realtime">Канал доставки в реальному часі (SignalR).</param>
internal sealed class NotificationSender(NotificationsDbContext db, FootballClub.BuildingBlocks.Web.IStaffRealtime realtime) : INotificationSender
{
    /// <inheritdoc />
    public async Task SendAsync(Guid userId, string titleKey, object payload, CancellationToken ct = default)
    {
        db.UserNotifications.Add(new UserNotification
        {
            UserId = userId, TitleKey = titleKey, Payload = JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        await db.SaveChangesAsync(ct);
        try { await realtime.NotificationCreatedAsync(userId, titleKey, ct); }
        catch (Exception) { /* сповіщення залишається в БД і з'явиться при наступному запиті */ }
    }
}

/// <summary>Сповіщення у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="TitleKey">Ключ локалізації заголовка.</param>
/// <param name="Payload">Дані.</param>
/// <param name="CreatedAt">Момент створення.</param>
/// <param name="ReadAt">Момент прочитання.</param>
public sealed record NotificationDto(Guid Id, string TitleKey, JsonElement Payload, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);

/// <summary>Підключення модуля Notifications до DI хоста Core.</summary>
public static class NotificationsModuleExtensions
{
    /// <summary>Підключає БД модуля, <see cref="INotificationSender"/> і сервіси.</summary>
    /// <param name="services">Колекція сервісів.</param>
    /// <param name="configuration">Конфігурація.</param>
    public static IServiceCollection AddNotificationsModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.TryAddSingleton<FootballClub.BuildingBlocks.Web.IStaffRealtime, FootballClub.BuildingBlocks.Web.NullStaffRealtime>();
        services.AddScoped<INotificationSender, NotificationSender>();
        services.AddMessageChannels();
        services.AddScoped<ReminderService>();
        services.AddHostedService<ReminderWorker>();
        return services.AddModuleDatabase<NotificationsDbContext>(configuration, NotificationsModuleInfo.Schema, o => new NotificationsDbContext(o));
    }

    /// <summary>Підключає <c>GET /api/v1/notifications</c> (власні) і <c>POST /api/v1/notifications/{id}/read</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapNotificationsEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/notifications", async (HttpContext http, NotificationsDbContext db, bool? unread, int? page, int? pageSize, CancellationToken ct) =>
        {
            var uid = http.User.UserIdOf();
            var q = db.UserNotifications.AsNoTracking().Where(n => n.UserId == uid);
            if (unread == true) q = q.Where(n => n.ReadAt == null);
            var (p, ps) = ApiResults.Normalize(page, pageSize);
            var total = await q.CountAsync(ct);
            var rows = await q.OrderByDescending(n => n.CreatedAt).Skip((p - 1) * ps).Take(ps).ToListAsync(ct);
            var items = rows.Select(n => new NotificationDto(n.Id, n.TitleKey, JsonDocument.Parse(n.Payload).RootElement.Clone(), n.CreatedAt, n.ReadAt)).ToList();
            return Results.Ok(new PagedResult<NotificationDto>(items, p, ps, total));
        }).RequireAuthorization();

        app.MapPost("/api/v1/notifications/{id:guid}/read", async (Guid id, HttpContext http, NotificationsDbContext db, CancellationToken ct) =>
        {
            var uid = http.User.UserIdOf();
            var n = await db.UserNotifications.FirstOrDefaultAsync(x => x.Id == id && x.UserId == uid, ct);
            if (n is null) return Results.NotFound();
            n.ReadAt ??= DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization();
        app.MapReminderEndpoints();
        return app;
    }
}
