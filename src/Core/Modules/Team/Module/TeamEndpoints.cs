using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Team;

/// <summary>Команда у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Name">Назва.</param>
/// <param name="Category">Категорія.</param>
/// <param name="AgeGroup">Вікова група.</param>
/// <param name="Version">Версія.</param>
public sealed record TeamDto(Guid Id, string Name, TeamCategory Category, string? AgeGroup, uint Version);

/// <summary>Тіло запиту створення команди.</summary>
/// <param name="Name">Назва.</param>
/// <param name="Category">Категорія.</param>
/// <param name="AgeGroup">Вікова група.</param>
public sealed record CreateTeamRequest(string Name, TeamCategory Category, string? AgeGroup);

/// <summary>Працівник у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="UserId">Обліковий запис.</param>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="Position">Посада.</param>
/// <param name="Department">Відділ.</param>
/// <param name="TeamIds">Команди.</param>
/// <param name="Version">Версія.</param>
public sealed record StaffDto(Guid Id, Guid? UserId, string FirstName, string LastName, string Position, string Department, Guid[] TeamIds, uint Version);

/// <summary>Тіло запиту створення працівника.</summary>
/// <param name="UserId">Обліковий запис Identity.</param>
/// <param name="FirstName">Ім'я.</param>
/// <param name="LastName">Прізвище.</param>
/// <param name="Position">Посада.</param>
/// <param name="Department">Відділ.</param>
/// <param name="TeamIds">Команди.</param>
public sealed record CreateStaffRequest(Guid? UserId, string FirstName, string LastName, string Position, string Department, Guid[]? TeamIds);

/// <summary>Ендпоїнти довідників команд і працівників.</summary>
public static class TeamEndpoints
{
    /// <summary>Допустимі відділи працівників.</summary>
    public static readonly string[] Departments = ["Coaching", "Medical", "Scouting", "Management", "Administration"];

    /// <summary>Підключає <c>/api/v1/teams</c> і <c>/api/v1/staff</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapTeamEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/teams", async (TeamDbContext db, CancellationToken ct) =>
            Results.Ok((await db.Teams.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct))
                .Select(t => new TeamDto(t.Id, t.Name, t.Category, t.AgeGroup, t.Version))))
            .RequireAuthorization(p => p.RequireRole(TeamAccess.MatchRead));

        app.MapPost("/api/v1/teams", async (CreateTeamRequest r, TeamDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name)) return ApiResults.Problem(Error.Validation("team.team.name_required", "Назва обов'язкова"));
            var t = new Team(r.Name.Trim(), r.Category, r.AgeGroup);
            db.Teams.Add(t);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/teams/{t.Id}", new TeamDto(t.Id, t.Name, t.Category, t.AgeGroup, t.Version));
        }).RequireAuthorization(p => p.RequireRole(Roles.Admin));

        app.MapGet("/api/v1/staff", async (TeamDbContext db, CancellationToken ct) =>
            Results.Ok((await db.Staff.AsNoTracking().OrderBy(s => s.LastName).ToListAsync(ct))
                .Select(s => new StaffDto(s.Id, s.UserId, s.FirstName, s.LastName, s.Position, s.Department, s.TeamIds, s.Version))))
            .RequireAuthorization(p => p.RequireRole(TeamAccess.StaffRead));

        app.MapPost("/api/v1/staff", async (CreateStaffRequest r, TeamDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.FirstName) || string.IsNullOrWhiteSpace(r.LastName))
                return ApiResults.Problem(Error.Validation("team.staff.name_required", "Ім'я та прізвище обов'язкові"));
            if (!Departments.Contains(r.Department)) return ApiResults.Problem(Error.Validation("team.staff.department_invalid", "Невідомий відділ"));
            var s = new StaffMember(r.UserId, r.FirstName.Trim(), r.LastName.Trim(), r.Position?.Trim() ?? "", r.Department, r.TeamIds ?? []);
            db.Staff.Add(s);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/staff/{s.Id}", new StaffDto(s.Id, s.UserId, s.FirstName, s.LastName, s.Position, s.Department, s.TeamIds, s.Version));
        }).RequireAuthorization(p => p.RequireRole(TeamAccess.StaffWrite));

        return app;
    }

    /// <summary>Підключає всі ендпоїнти модуля Team.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapTeamModuleEndpoints(this IEndpointRouteBuilder app) =>
        app.MapTeamEndpoints().MapExternalIdEndpoints().MapPlayerEndpoints().MapMatchEndpoints().MapSquadEndpoints();
}
