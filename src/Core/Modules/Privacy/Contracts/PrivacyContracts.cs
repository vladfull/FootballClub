using System.Text.Json.Nodes;

namespace FootballClub.Core.Modules.Privacy.Contracts;

/// <summary>Публічні метадані модуля Privacy сервісу Core.</summary>
public static class PrivacyModuleInfo
{
    /// <summary>Назва схеми PostgreSQL, якою володіє модуль.</summary>
    public const string Schema = "privacy";
}

/// <summary>Тип суб'єкта персональних даних.</summary>
public enum SubjectType
{
    /// <summary>Гравець.</summary>
    Player,
    /// <summary>Працівник клубу.</summary>
    Staff,
    /// <summary>Вболівальник.</summary>
    Fan
}

/// <summary>Кандидат на анонімізацію за строками зберігання.</summary>
/// <param name="Type">Тип суб'єкта.</param>
/// <param name="SubjectId">Ідентифікатор суб'єкта.</param>
public sealed record RetentionCandidate(SubjectType Type, Guid SubjectId);

/// <summary>
/// Учасник експорту/анонімізації персональних даних: кожен модуль Core, що зберігає персональні дані, реалізує цей інтерфейс
/// для своїх даних і сам їх змінює у своїй схемі. Дані інших сервісів збираються окремо через їхні API.
/// </summary>
public interface IPersonalDataContributor
{
    /// <summary>Назва розділу в архіві експорту (латиницею).</summary>
    string Section { get; }

    /// <summary>Чи розділ медичний: його експорт додається лише після підтвердження користувачем ролі Medical.</summary>
    bool IsMedical { get; }

    /// <summary>Повертає дані суб'єкта розділу або <c>null</c>, якщо розділ суб'єкта не стосується.</summary>
    /// <param name="type">Тип суб'єкта.</param>
    /// <param name="subjectId">Ідентифікатор суб'єкта.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<JsonObject?> ExportAsync(SubjectType type, Guid subjectId, CancellationToken ct);

    /// <summary>Замінює персональні поля суб'єкта псевдонімом, зберігаючи агреговану статистику; повертає кількість змінених записів.</summary>
    /// <param name="type">Тип суб'єкта.</param>
    /// <param name="subjectId">Ідентифікатор суб'єкта.</param>
    /// <param name="pseudonym">Псевдонім (стабільний для суб'єкта).</param>
    /// <param name="ct">Токен скасування.</param>
    Task<int> AnonymizeAsync(SubjectType type, Guid subjectId, string pseudonym, CancellationToken ct);

    /// <summary>Ідентифікатор облікового запису Identity, пов'язаного з суб'єктом (для каскаду в Identity); за замовчуванням немає.</summary>
    /// <param name="type">Тип суб'єкта.</param>
    /// <param name="subjectId">Ідентифікатор суб'єкта.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<Guid?> LinkedUserIdAsync(SubjectType type, Guid subjectId, CancellationToken ct) => Task.FromResult<Guid?>(null);
}

/// <summary>Джерело кандидатів на анонімізацію за строками зберігання: наприклад, модуль контрактів знає дату завершення відносин.</summary>
public interface IRetentionSource
{
    /// <summary>Суб'єкти, відносини з якими завершилися до <paramref name="cutoff"/>.</summary>
    /// <param name="cutoff">Межова дата.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<RetentionCandidate>> ExpiredAsync(DateOnly cutoff, CancellationToken ct);
}
