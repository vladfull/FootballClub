namespace FootballClub.Core.Modules.Scouting.Contracts;

/// <summary>Дані кандидата для створення гравця (етап M4 наповнює реалізацію).</summary>
/// <param name="Id">Ідентифікатор кандидата.</param>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="BirthDate">Дата народження.</param>
/// <param name="Nationalities">Громадянства.</param>
/// <param name="Positions">Позиції.</param>
/// <param name="ConvertedPlayerId">Гравець, на якого кандидата вже перетворено.</param>
public sealed record CandidateSnapshot(Guid Id, string FirstName, string LastName, DateOnly BirthDate,
    IReadOnlyList<string> Nationalities, IReadOnlyList<string> Positions, Guid? ConvertedPlayerId = null);

/// <summary>Доступ Team до кандидатів Scouting (контракт між модулями).</summary>
public interface ICandidateDirectory
{
    /// <summary>Повертає кандидата або <c>null</c>.</summary>
    /// <param name="candidateId">Ідентифікатор кандидата.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<CandidateSnapshot?> GetAsync(Guid candidateId, CancellationToken ct);

    /// <summary>Шукає кандидата-дублікат за прізвищем, датою народження та громадянством.</summary>
    /// <param name="lastName">Прізвище.</param>
    /// <param name="birthDate">Дата народження.</param>
    /// <param name="nationalities">Громадянства.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<Guid?> FindDuplicateAsync(string lastName, DateOnly birthDate, IReadOnlyCollection<string> nationalities, CancellationToken ct);

    /// <summary>Позначає кандидата перетвореним на гравця (<c>converted_player_id</c>).</summary>
    /// <param name="candidateId">Кандидат.</param>
    /// <param name="playerId">Створений гравець.</param>
    /// <param name="ct">Токен скасування.</param>
    Task MarkConvertedAsync(Guid candidateId, Guid playerId, CancellationToken ct);
}
