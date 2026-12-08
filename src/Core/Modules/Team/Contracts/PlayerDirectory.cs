namespace FootballClub.Core.Modules.Team.Contracts;

/// <summary>Короткі відомості про гравця для інших модулів (без чутливих даних).</summary>
/// <param name="Id">Ідентифікатор гравця.</param>
/// <param name="TeamId">Команда гравця.</param>
/// <param name="FullName">Прізвище та ім'я.</param>
/// <param name="Status">Статус гравця (<c>Active</c>, <c>Archived</c> тощо).</param>
public sealed record PlayerBrief(Guid Id, Guid TeamId, string FullName, string Status);

/// <summary>Короткі відомості про працівника для інших модулів.</summary>
/// <param name="UserId">Обліковий запис Identity (якщо прив'язаний).</param>
/// <param name="FullName">Прізвище та ім'я.</param>
/// <param name="Position">Посада.</param>
/// <param name="Department">Відділ.</param>
/// <param name="TeamIds">Команди працівника.</param>
public sealed record StaffBrief(Guid? UserId, string FullName, string Position, string Department, Guid[] TeamIds);

/// <summary>Довідник гравців і працівників, доступний іншим модулям без прямого доступу до схеми <c>team</c>.</summary>
public interface IPlayerDirectory
{
    /// <summary>Повертає відомості про гравця або <c>null</c>.</summary>
    /// <param name="playerId">Гравець.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<PlayerBrief?> GetAsync(Guid playerId, CancellationToken ct);

    /// <summary>Повертає неархівованих гравців команди.</summary>
    /// <param name="teamId">Команда.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<PlayerBrief>> ListByTeamAsync(Guid teamId, CancellationToken ct);

    /// <summary>Повертає гравців за переліком ідентифікаторів.</summary>
    /// <param name="ids">Ідентифікатори.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<PlayerBrief>> GetManyAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct);

    /// <summary>Повертає працівників відділу (наприклад, <c>Management</c>, <c>Coaching</c>).</summary>
    /// <param name="department">Відділ.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyList<StaffBrief>> StaffAsync(string department, CancellationToken ct);

    /// <summary>Зіставляє зовнішні ідентифікатори провайдера з гравцями.</summary>
    /// <param name="provider">Провайдер.</param>
    /// <param name="externalIds">Ідентифікатори у системі провайдера.</param>
    /// <param name="ct">Токен скасування.</param>
    /// <returns>Словник «зовнішній ідентифікатор → гравець» лише для знайдених.</returns>
    Task<IReadOnlyDictionary<string, PlayerBrief>> ResolveExternalAsync(string provider, IReadOnlyCollection<string> externalIds, CancellationToken ct);
}

/// <summary>Внутрішня подія «допуск гравця змінився»: Team позначає заявки на матчі.</summary>
public interface ISquadReviewService
{
    /// <summary>Позначає <c>NeedsReview</c> заявки на майбутні матчі, у яких є гравець.</summary>
    /// <param name="playerId">Гравець, чий допуск став обмеженим.</param>
    /// <param name="ct">Токен скасування.</param>
    /// <returns>Пари «матч, команда» заявок, що змінили статус (для push у SignalR).</returns>
    Task<IReadOnlyList<SquadReviewMark>> MarkNeedsReviewAsync(Guid playerId, CancellationToken ct);
}

/// <summary>Заявка, позначена як така, що потребує перегляду.</summary>
/// <param name="MatchId">Матч.</param>
/// <param name="SquadId">Заявка.</param>
/// <param name="TeamId">Команда гравця.</param>
public sealed record SquadReviewMark(Guid MatchId, Guid SquadId, Guid TeamId);
