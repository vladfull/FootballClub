namespace FootballClub.Core.Modules.Medical.Contracts;

/// <summary>Статус допуску з обмеженнями: усе, що дозволено бачити тренерському штабу (без діагнозу).</summary>
/// <param name="Status">Статус допуску.</param>
/// <param name="Restrictions">Обмеження для <see cref="ClearanceState.LimitedClearance"/>.</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
public sealed record ClearanceInfo(ClearanceState Status, string? Restrictions, DateOnly? ExpectedReturnDate);

/// <summary>Читання статусів допуску іншими модулями (наприклад, Team для правил заявки). Діагнозів не віддає.</summary>
public interface IClearanceLookup
{
    /// <summary>Повертає статуси допуску гравців; гравці без запису вважаються <see cref="ClearanceState.Cleared"/>.</summary>
    /// <param name="playerIds">Гравці.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyDictionary<Guid, ClearanceState>> GetStatesAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken ct);

    /// <summary>Повертає статус, обмеження й очікувану дату повернення гравців (попередження про <c>LimitedClearance</c>).</summary>
    /// <param name="playerIds">Гравці.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<IReadOnlyDictionary<Guid, ClearanceInfo>> GetInfoAsync(IReadOnlyCollection<Guid> playerIds, CancellationToken ct);
}
