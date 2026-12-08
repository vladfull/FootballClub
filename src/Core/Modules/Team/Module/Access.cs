using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Team;

/// <summary>Правила доступу до даних команди за ролями.</summary>
public static class TeamAccess
{
    /// <summary>Ролі, що читають профіль гравця.</summary>
    public static readonly string[] PlayerRead =
        [Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector, Roles.Legal, Roles.HR, Roles.Finance];

    /// <summary>Ролі, доступ яких обмежено призначеними командами.</summary>
    public static readonly string[] TeamScoped = [Roles.Coach, Roles.Medical, Roles.SportsScience];

    /// <summary>Ролі, що створюють і архівують гравців.</summary>
    public static readonly string[] PlayerWrite = [Roles.Admin, Roles.Legal];

    /// <summary>Ролі, що бачать паспортні дані та контакт опікуна.</summary>
    public static readonly string[] PlayerSensitive = [Roles.Admin, Roles.Legal, Roles.HR];

    /// <summary>Ролі, що читають календар матчів (усі, крім вболівальника).</summary>
    public static readonly string[] MatchRead = Roles.All.Where(r => r != Roles.Fan).ToArray();

    /// <summary>Ролі, що створюють і редагують матчі.</summary>
    public static readonly string[] MatchWrite = [Roles.Admin, Roles.Coach, Roles.TicketManager];

    /// <summary>Ролі, що переносять, призупиняють, відновлюють і скасовують матчі.</summary>
    public static readonly string[] MatchLifecycle = [Roles.Admin, Roles.TicketManager];

    /// <summary>Ролі, що вносять результат матчу.</summary>
    public static readonly string[] MatchResult = [Roles.Admin, Roles.Coach];

    /// <summary>Ролі, що читають довідник працівників.</summary>
    public static readonly string[] StaffRead = [Roles.Admin, Roles.HR, Roles.SportingDirector];

    /// <summary>Ролі, що змінюють довідник працівників.</summary>
    public static readonly string[] StaffWrite = [Roles.Admin, Roles.HR];

    /// <summary>
    /// Повертає команди, якими обмежено доступ користувача, або <c>null</c>, якщо обмеження немає
    /// (хоча б одна з ролей не прив'язана до команди).
    /// </summary>
    /// <param name="roles">Ролі користувача.</param>
    /// <param name="teams">Команди користувача.</param>
    public static IReadOnlyCollection<Guid>? Scope(IReadOnlyCollection<string> roles, IReadOnlyCollection<Guid> teams) =>
        roles.Any(r => PlayerRead.Contains(r) && !TeamScoped.Contains(r)) ? null : teams;
}

/// <summary>Реалізація <see cref="IPlayerAccessService"/>.</summary>
/// <param name="db">Контекст модуля.</param>
internal sealed class PlayerAccessService(TeamDbContext db) : IPlayerAccessService
{
    /// <inheritdoc />
    public async Task<bool> CanReadAsync(IReadOnlyCollection<string> roles, IReadOnlyCollection<Guid> teams, Guid playerId, CancellationToken ct)
    {
        if (!roles.Any(r => TeamAccess.PlayerRead.Contains(r))) return false;
        var scope = TeamAccess.Scope(roles, teams);
        var player = await db.Players.AsNoTracking().Where(p => p.Id == playerId).Select(p => new { p.TeamId }).FirstOrDefaultAsync(ct);
        return player is not null && (scope is null || scope.Contains(player.TeamId));
    }
}
