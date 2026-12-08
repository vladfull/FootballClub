namespace FootballClub.Core.Modules.Notifications.Contracts;

/// <summary>Надсилання внутрішніх сповіщень кабінету (<c>notifications.user_notifications</c>).</summary>
public interface INotificationSender
{
    /// <summary>Створює сповіщення для користувача.</summary>
    /// <param name="userId">Одержувач.</param>
    /// <param name="titleKey">Ключ локалізації заголовка (напр. <c>notification.player_registered</c>).</param>
    /// <param name="payload">Дані для підстановки (серіалізуються в JSON).</param>
    /// <param name="ct">Токен скасування.</param>
    Task SendAsync(Guid userId, string titleKey, object payload, CancellationToken ct = default);
}
