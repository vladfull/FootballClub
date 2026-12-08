namespace FootballClub.Core.Modules.Team.Contracts;

/// <summary>Перевірка доступу до профілю гравця за роллю та командами користувача.</summary>
public interface IPlayerAccessService
{
    /// <summary>Чи може користувач прочитати дані гравця (з урахуванням призначення до команди).</summary>
    /// <param name="roles">Ролі користувача.</param>
    /// <param name="teams">Команди, призначені користувачу.</param>
    /// <param name="playerId">Гравець.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<bool> CanReadAsync(IReadOnlyCollection<string> roles, IReadOnlyCollection<Guid> teams, Guid playerId, CancellationToken ct);
}
