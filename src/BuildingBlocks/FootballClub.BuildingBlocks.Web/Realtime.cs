namespace FootballClub.BuildingBlocks.Web;

/// <summary>Повідомлення про зміну допуску для реального часу (без діагнозу).</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="TeamId">Команда.</param>
/// <param name="Status">Новий статус допуску.</param>
/// <param name="ReasonPublic">Причина без діагнозу.</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
/// <param name="ChangedAt">Момент зміни.</param>
public sealed record ClearanceChangedMessage(Guid PlayerId, Guid TeamId, string Status, string? ReasonPublic,
    DateOnly? ExpectedReturnDate, DateTimeOffset ChangedAt);

/// <summary>Повідомлення про заявку на матч, що потребує перегляду.</summary>
/// <param name="MatchId">Матч.</param>
/// <param name="SquadId">Заявка.</param>
/// <param name="PlayerId">Гравець, через якого потрібен перегляд.</param>
/// <param name="TeamId">Команда.</param>
public sealed record SquadNeedsReviewMessage(Guid MatchId, Guid SquadId, Guid PlayerId, Guid TeamId);

/// <summary>Канал доставки подій у реальному часі (SignalR); за замовчуванням нічого не робить.</summary>
public interface IStaffRealtime
{
    /// <summary>Розсилає зміну допуску групі <c>team:{teamId}</c>.</summary>
    /// <param name="message">Повідомлення.</param>
    /// <param name="ct">Токен скасування.</param>
    Task ClearanceChangedAsync(ClearanceChangedMessage message, CancellationToken ct);

    /// <summary>Розсилає групі <c>team:{teamId}</c> повідомлення, що заявка потребує перегляду.</summary>
    /// <param name="message">Повідомлення.</param>
    /// <param name="ct">Токен скасування.</param>
    Task SquadNeedsReviewAsync(SquadNeedsReviewMessage message, CancellationToken ct);

    /// <summary>Повідомляє користувача (<c>user:{userId}</c>) про нове сповіщення.</summary>
    /// <param name="userId">Одержувач.</param>
    /// <param name="titleKey">Ключ заголовка.</param>
    /// <param name="ct">Токен скасування.</param>
    Task NotificationCreatedAsync(Guid userId, string titleKey, CancellationToken ct);

    /// <summary>Повідомляє імпортера (<c>user:{userId}</c>), що імпорт навантаження завершено.</summary>
    /// <param name="userId">Користувач, який запустив імпорт.</param>
    /// <param name="batchId">Пакет імпорту.</param>
    /// <param name="ct">Токен скасування.</param>
    Task ImportCompletedAsync(Guid userId, Guid batchId, CancellationToken ct);
}

/// <summary>Реалізація <see cref="IStaffRealtime"/> без доставки (тести, сервіси без хаба).</summary>
public sealed class NullStaffRealtime : IStaffRealtime
{
    /// <inheritdoc />
    public Task ClearanceChangedAsync(ClearanceChangedMessage message, CancellationToken ct) => Task.CompletedTask;
    /// <inheritdoc />
    public Task SquadNeedsReviewAsync(SquadNeedsReviewMessage message, CancellationToken ct) => Task.CompletedTask;
    /// <inheritdoc />
    public Task NotificationCreatedAsync(Guid userId, string titleKey, CancellationToken ct) => Task.CompletedTask;
    /// <inheritdoc />
    public Task ImportCompletedAsync(Guid userId, Guid batchId, CancellationToken ct) => Task.CompletedTask;
}
