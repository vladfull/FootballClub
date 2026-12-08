using System.Security.Claims;
using FootballClub.BuildingBlocks.Web;

namespace FootballClub.Core.Modules.Training;

/// <summary>Правила доступу до тренувань і навантаження (Admin/Medical/SportingDirector — R, Coach/SportsScience — CRUD, Executive — A).</summary>
public static class TrainingAccess
{
    /// <summary>Ролі, що читають тренування.</summary>
    public static readonly string[] Read = [Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector];

    /// <summary>Ролі, що створюють і змінюють тренування, імпортують навантаження.</summary>
    public static readonly string[] Write = [Roles.Coach, Roles.SportsScience];

    /// <summary>Ролі, що читають агрегати (без персональних даних).</summary>
    public static readonly string[] Aggregate = [Roles.Admin, Roles.Coach, Roles.Medical, Roles.SportsScience, Roles.SportingDirector, Roles.Executive];

    /// <summary>Команди користувача, якщо його доступ обмежено командами (Coach, Medical, SportsScience), інакше <c>null</c>.</summary>
    /// <param name="u">Користувач.</param>
    public static IReadOnlyCollection<Guid>? ScopeOf(ClaimsPrincipal u)
    {
        var roles = u.RolesOf();
        return roles.Contains(Roles.Admin) || roles.Contains(Roles.SportingDirector) || roles.Contains(Roles.Executive) ? null : u.TeamsOf();
    }

    /// <summary>Чи має користувач доступ до команди.</summary>
    /// <param name="u">Користувач.</param>
    /// <param name="teamId">Команда.</param>
    public static bool CanAccess(ClaimsPrincipal u, Guid teamId) => ScopeOf(u) is not { } s || s.Contains(teamId);
}
