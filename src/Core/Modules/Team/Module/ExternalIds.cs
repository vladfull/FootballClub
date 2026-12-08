using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Team;

/// <summary>Відповідність гравця ідентифікатору у зовнішній системі, напр. GPS-провайдера (<c>team.player_external_ids</c>).</summary>
[Audited]
public sealed class PlayerExternalId
{
    /// <summary>Ідентифікатор запису.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Провайдер (<c>GPS</c>, <c>Catapult</c> тощо).</summary>
    public string Provider { get; set; } = "";
    /// <summary>Ідентифікатор у системі провайдера.</summary>
    public string ExternalId { get; set; } = "";
}

/// <summary>Тіло запиту прив'язки зовнішнього ідентифікатора.</summary>
/// <param name="ExternalId">Ідентифікатор у системі провайдера.</param>
public sealed record PutExternalIdRequest(string ExternalId);

/// <summary>Зовнішній ідентифікатор гравця у відповіді API.</summary>
/// <param name="Provider">Провайдер.</param>
/// <param name="ExternalId">Ідентифікатор.</param>
public sealed record ExternalIdDto(string Provider, string ExternalId);

/// <summary>Ендпоїнти адміністрування зовнішніх ідентифікаторів гравців: лише Admin.</summary>
public static class ExternalIdEndpoints
{
    /// <summary>Підключає <c>/api/v1/players/{id}/external-ids</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapExternalIdEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/players/{id:guid}/external-ids").RequireAuthorization(Policies.AdminOnly);

        g.MapGet("", async (Guid id, TeamDbContext db, CancellationToken ct) =>
            !await db.Players.AnyAsync(p => p.Id == id, ct) ? ApiResults.Problem(Error.NotFound("team.player.not_found", "Гравця не знайдено"))
            : Results.Ok(await db.ExternalIds.AsNoTracking().Where(x => x.PlayerId == id).OrderBy(x => x.Provider)
                .Select(x => new ExternalIdDto(x.Provider, x.ExternalId)).ToListAsync(ct)));

        g.MapPut("/{provider}", async (Guid id, string provider, PutExternalIdRequest r, TeamDbContext db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(provider) || provider.Length > 40 || string.IsNullOrWhiteSpace(r.ExternalId) || r.ExternalId.Length > 100)
                return ApiResults.Problem(Error.Validation("team.external_id.invalid", "Вкажіть провайдера (до 40) та ідентифікатор (до 100 символів)"));
            if (!await db.Players.AnyAsync(p => p.Id == id, ct)) return ApiResults.Problem(Error.NotFound("team.player.not_found", "Гравця не знайдено"));
            var ext = r.ExternalId.Trim();
            var taken = await db.ExternalIds.FirstOrDefaultAsync(x => x.Provider == provider && x.ExternalId == ext, ct);
            if (taken is not null && taken.PlayerId != id)
                return ApiResults.Problem(Error.Conflict("team.external_id.taken", "Цей зовнішній ідентифікатор уже прив'язано до іншого гравця"));
            var row = await db.ExternalIds.FirstOrDefaultAsync(x => x.PlayerId == id && x.Provider == provider, ct);
            if (row is null) db.ExternalIds.Add(new PlayerExternalId { PlayerId = id, Provider = provider, ExternalId = ext });
            else row.ExternalId = ext;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new ExternalIdDto(provider, ext));
        });

        g.MapDelete("/{provider}", async (Guid id, string provider, TeamDbContext db, CancellationToken ct) =>
        {
            var row = await db.ExternalIds.FirstOrDefaultAsync(x => x.PlayerId == id && x.Provider == provider, ct);
            if (row is null) return ApiResults.Problem(Error.NotFound("team.external_id.not_found", "Прив'язку не знайдено"));
            db.ExternalIds.Remove(row); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        return app;
    }
}
