namespace FootballClub.Core.Modules.Notifications.Contracts;

/// <summary>Вид нагадування.</summary>
public enum ReminderKind
{
    /// <summary>Закінчення контракту.</summary>
    ContractExpiry,
    /// <summary>Закриття трансферного вікна.</summary>
    TransferDeadline,
    /// <summary>Кінцевий строк реєстрації.</summary>
    RegistrationDeadline,
    /// <summary>Медичний огляд.</summary>
    Checkup
}

/// <summary>Подія, про яку треба нагадати до настання дати.</summary>
/// <param name="Kind">Вид.</param>
/// <param name="TargetId">Ідентифікатор об'єкта (контракт, вікно).</param>
/// <param name="DueDate">Дата події (закінчення, закриття).</param>
/// <param name="Subject">Короткий опис об'єкта для тексту нагадування (напр. гравець або назва вікна).</param>
/// <param name="RecipientRoles">Ролі, яким адресовано нагадування.</param>
public sealed record ReminderTarget(ReminderKind Kind, Guid TargetId, DateOnly DueDate, string Subject, IReadOnlyList<string> RecipientRoles);

/// <summary>Джерело подій для нагадувань; реалізується модулями-власниками даних (звʼязок лише через .Contracts).</summary>
public interface IReminderSource
{
    /// <summary>Повертає події, чия дата потрапляє в проміжок <c>[today, today + maxDays]</c>.</summary>
    /// <param name="today">Поточна дата (UTC).</param>
    /// <param name="maxDays">Найбільший горизонт, дн.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<ReminderTarget>> GetTargetsAsync(DateOnly today, int maxDays, CancellationToken ct);
}
