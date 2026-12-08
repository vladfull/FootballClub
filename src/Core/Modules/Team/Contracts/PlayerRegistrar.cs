namespace FootballClub.Core.Modules.Team.Contracts;

/// <summary>Результат реєстрації гравця.</summary>
/// <param name="Success">Чи успішно.</param>
/// <param name="PlayerId">Гравець (за успіху).</param>
/// <param name="Code">Машинний код помилки.</param>
/// <param name="Message">Опис помилки.</param>
public sealed record RegistrationResult(bool Success, Guid? PlayerId, string? Code = null, string? Message = null);

/// <summary>Реєстрація гравця за наслідками трансферу; контракт між Contracts і Team.</summary>
public interface IPlayerRegistrar
{
    /// <summary>
    /// Робить кандидата активним гравцем: якщо кандидата вже перетворено — активує наявного гравця, інакше створює нового у вказаній команді
    /// (ідемпотентно: повторний виклик повертає того самого гравця).
    /// </summary>
    /// <param name="candidateId">Кандидат.</param>
    /// <param name="teamId">Команда для нового гравця (потрібна, якщо кандидата ще не перетворено).</param>
    /// <param name="firstNameEn">Ім'я латиницею (за замовчуванням — ім'я кандидата).</param>
    /// <param name="lastNameEn">Прізвище латиницею (за замовчуванням — прізвище кандидата).</param>
    /// <param name="ct">Токен скасування.</param>
    Task<RegistrationResult> RegisterFromCandidateAsync(Guid candidateId, Guid? teamId, string? firstNameEn, string? lastNameEn, CancellationToken ct);

    /// <summary>Переводить наявного гравця у статус <c>Active</c>, якщо він ще очікує реєстрації.</summary>
    /// <param name="playerId">Гравець.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<RegistrationResult> ActivatePlayerAsync(Guid playerId, CancellationToken ct);
}
