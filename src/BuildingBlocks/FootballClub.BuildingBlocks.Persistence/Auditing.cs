using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FootballClub.BuildingBlocks.Persistence;

/// <summary>Позначає сутність, зміни якої записуються в <c>audit.change_log</c>.</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AuditedAttribute : Attribute;

/// <summary>Позначає властивість, значення якої не потрапляє в журнал змін відкритим текстом (замість нього — <c>"&lt;encrypted&gt;"</c>).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditMaskedAttribute : Attribute;

/// <summary>Контекст поточного користувача/запиту для журналів аудиту.</summary>
public interface ICurrentUser
{
    /// <summary>Ідентифікатор користувача (claim <c>sub</c>); <c>null</c> для системних дій.</summary>
    Guid? UserId { get; }
    /// <summary>Ідентифікатор кореляції запиту.</summary>
    string? CorrelationId { get; }
    /// <summary>IP-адреса клієнта.</summary>
    string? Ip { get; }
    /// <summary>Причина зміни, передана клієнтом (заголовок <c>X-Change-Reason</c>).</summary>
    string? Reason { get; }
}

/// <summary>Користувач за замовчуванням для системних операцій без HTTP-контексту.</summary>
public sealed class SystemUser : ICurrentUser
{
    /// <inheritdoc />
    public Guid? UserId => null;
    /// <inheritdoc />
    public string? CorrelationId => null;
    /// <inheritdoc />
    public string? Ip => null;
    /// <inheritdoc />
    public string? Reason => null;
}

/// <summary>
/// Перехоплювач <see cref="DbContext.SaveChanges()"/>: для сутностей з <see cref="AuditedAttribute"/> додає рядки в
/// <c>audit.change_log</c> у тій самій транзакції.
/// </summary>
/// <param name="user">Поточний користувач.</param>
public sealed class AuditSaveChangesInterceptor(ICurrentUser user) : SaveChangesInterceptor
{
    /// <summary>Значення, що замінює маскований вміст полів.</summary>
    public const string Masked = "<encrypted>";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is { } c) Record(c);
        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is { } c) Record(c);
        return ValueTask.FromResult(result);
    }

    private void Record(DbContext db)
    {
        db.ChangeTracker.DetectChanges();
        var entries = db.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified
                        && e.Entity.GetType().GetCustomAttribute<AuditedAttribute>() is not null)
            .ToList();
        if (entries.Count == 0) return;
        if (db.Model.FindEntityType(typeof(AuditChangeLogEntry)) is null)
            throw new InvalidOperationException($"{db.GetType().Name}: застосуйте ApplyAuditLogs(true) до моделі, щоб аудит був можливий.");
        foreach (var e in entries)
        {
            var entry = Build(e);
            if (entry is not null) db.Set<AuditChangeLogEntry>().Add(entry);
        }
    }

    private AuditChangeLogEntry? Build(EntityEntry e)
    {
        var added = e.State == EntityState.Added;
        var changes = new List<object>();
        string? newStatus = null;
        var onlyStatus = true;
        var anonymizing = !added && e.Properties.Any(x => x.Metadata.Name == "Status" && x.IsModified && x.CurrentValue?.ToString() == "Anonymized");
        foreach (var p in e.Properties)
        {
            if (!added && !p.IsModified) continue;
            var name = p.Metadata.Name;
            if (name is "CreatedAt" or "UpdatedAt" or "Version") continue;
            var masked = p.Metadata.PropertyInfo?.GetCustomAttribute<AuditMaskedAttribute>() is not null;
            if (!added && Equals(p.OriginalValue, p.CurrentValue)) continue;
            if (name == "Status") newStatus = p.CurrentValue?.ToString(); else onlyStatus = false;
            changes.Add(new
            {
                field = JsonNamingPolicy.CamelCase.ConvertName(name),
                old = added || masked || anonymizing ? (masked || anonymizing) && !added ? Masked : null : p.OriginalValue,
                @new = masked || anonymizing ? Masked : p.CurrentValue,
            });
        }
        if (changes.Count == 0) return null;
        var action = added ? "Created"
            : newStatus == "Archived" ? "Archived"
            : newStatus == "Anonymized" ? "Anonymized"
            : onlyStatus && newStatus is not null ? "StatusChanged" : "Updated";
        var key = e.Metadata.FindPrimaryKey()!.Properties.Select(p => e.Property(p.Name).CurrentValue?.ToString());
        return new AuditChangeLogEntry
        {
            EntityType = e.Metadata.ClrType.Name,
            EntityId = string.Join('|', key),
            Action = action,
            ChangedBy = user.UserId,
            Changes = JsonSerializer.Serialize(changes, Json),
            Reason = user.Reason,
            CorrelationId = user.CorrelationId,
        };
    }
}

/// <summary>Допоміжні методи запису журналу доступу (читання чутливих даних).</summary>
public static class AccessLogExtensions
{
    /// <summary>Додає запис у <c>audit.access_log</c> до поточного контексту; збережеться разом із <c>SaveChanges</c>.</summary>
    /// <param name="db">Контекст модуля (з <c>ApplyAuditLogs</c>).</param>
    /// <param name="user">Поточний користувач.</param>
    /// <param name="resourceType">Тип ресурсу.</param>
    /// <param name="resourceId">Ідентифікатор ресурсу.</param>
    /// <param name="action">Дія (за замовчуванням <c>Read</c>).</param>
    public static void LogAccess(this DbContext db, ICurrentUser user, string resourceType, string? resourceId, string action = "Read") =>
        db.Set<AuditAccessLogEntry>().Add(new AuditAccessLogEntry
        {
            UserId = user.UserId, ResourceType = resourceType, ResourceId = resourceId, Action = action, Ip = user.Ip,
        });

    /// <summary>Реєструє <see cref="ICurrentUser"/> за замовчуванням і перехоплювач аудиту.</summary>
    /// <param name="s">Колекція сервісів.</param>
    public static IServiceCollection AddAuditing(this IServiceCollection s)
    {
        s.TryAddScoped<ICurrentUser, SystemUser>();
        s.TryAddScoped<AuditSaveChangesInterceptor>();
        return s;
    }
}
