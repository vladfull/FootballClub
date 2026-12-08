using FootballClub.Core.Modules.Scouting.Contracts;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Team;

/// <summary>Реалізація <see cref="IPlayerRegistrar"/>.</summary>
/// <param name="db">Контекст Team.</param>
/// <param name="candidates">Каталог кандидатів Scouting.</param>
internal sealed class PlayerRegistrar(TeamDbContext db, ICandidateDirectory candidates) : IPlayerRegistrar
{
    /// <inheritdoc />
    public async Task<RegistrationResult> RegisterFromCandidateAsync(Guid candidateId, Guid? teamId, string? firstNameEn, string? lastNameEn, CancellationToken ct)
    {
        var c = await candidates.GetAsync(candidateId, ct);
        if (c is null) return new(false, null, "scouting.candidate_not_found", "Кандидата не знайдено");
        if (c.ConvertedPlayerId is { } existing) return await ActivatePlayerAsync(existing, ct);
        if (teamId is null) return new(false, null, "transfers.team_required", "Для створення гравця потрібна команда (teamId)");
        if (!await db.Teams.AnyAsync(t => t.Id == teamId, ct)) return new(false, null, "team.team_not_found", "Команду не знайдено");
        if (c.BirthDate.AddYears(18) > DateOnly.FromDateTime(DateTime.UtcNow))
            return new(false, null, "transfers.guardian_required", "Кандидат неповнолітній: спершу створіть гравця з контактом опікуна (POST /players/from-candidate/{id})");
        var p = new Player(c.FirstName, c.LastName, string.IsNullOrWhiteSpace(firstNameEn) ? c.FirstName : firstNameEn.Trim(),
            string.IsNullOrWhiteSpace(lastNameEn) ? c.LastName : lastNameEn.Trim(), c.BirthDate, c.Nationalities.ToArray(), null, c.Positions.ToArray(), null, null, null, null, teamId.Value, null);
        p.ChangeStatus(PlayerStatus.Active);
        db.Players.Add(p);
        await db.SaveChangesAsync(ct);
        await candidates.MarkConvertedAsync(candidateId, p.Id, ct);
        return new(true, p.Id);
    }

    /// <inheritdoc />
    public async Task<RegistrationResult> ActivatePlayerAsync(Guid playerId, CancellationToken ct)
    {
        var p = await db.Players.FirstOrDefaultAsync(x => x.Id == playerId, ct);
        if (p is null) return new(false, null, "team.player.not_found", "Гравця не знайдено");
        if (p.Status is PlayerStatus.Archived or PlayerStatus.Anonymized) return new(false, null, "team.player.archived", "Гравця архівовано");
        if (p.Status == PlayerStatus.PendingRegistration)
        {
            p.ChangeStatus(PlayerStatus.Active);
            await db.SaveChangesAsync(ct);
        }
        return new(true, p.Id);
    }
}
