using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FootballClub.BuildingBlocks.Persistence;
using FootballClub.Core.Modules.Privacy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Team;

/// <summary>Персональні дані гравців і працівників модуля Team: експорт і анонімізація.</summary>
/// <param name="db">Контекст Team.</param>
/// <param name="user">Поточний користувач для журналу змін.</param>
internal sealed class TeamPrivacyContributor(TeamDbContext db, ICurrentUser user) : IPersonalDataContributor
{
    /// <inheritdoc />
    public string Section => "team";

    /// <inheritdoc />
    public bool IsMedical => false;

    /// <inheritdoc />
    public async Task<JsonObject?> ExportAsync(SubjectType type, Guid subjectId, CancellationToken ct)
    {
        switch (type)
        {
            case SubjectType.Player:
                var p = await db.Players.AsNoTracking().FirstOrDefaultAsync(x => x.Id == subjectId, ct);
                if (p is null) return null;
                var ext = await db.ExternalIds.AsNoTracking().Where(x => x.PlayerId == subjectId).Select(x => new { x.Provider, x.ExternalId }).ToListAsync(ct);
                return new JsonObject
                {
                    ["id"] = p.Id, ["firstName"] = p.FirstName, ["lastName"] = p.LastName, ["firstNameEn"] = p.FirstNameEn, ["lastNameEn"] = p.LastNameEn,
                    ["birthDate"] = p.BirthDate.ToString("yyyy-MM-dd"), ["nationalities"] = JsonSerializer.SerializeToNode(p.Nationalities),
                    ["passportNo"] = p.PassportNo, ["positions"] = JsonSerializer.SerializeToNode(p.Positions), ["preferredFoot"] = p.PreferredFoot,
                    ["heightCm"] = p.HeightCm, ["weightKg"] = p.WeightKg, ["shirtNumber"] = p.ShirtNumber, ["teamId"] = p.TeamId,
                    ["status"] = p.Status.ToString(), ["guardianContact"] = p.GuardianContact, ["externalIds"] = JsonSerializer.SerializeToNode(ext),
                };
            case SubjectType.Staff:
                var s = await db.Staff.AsNoTracking().FirstOrDefaultAsync(x => x.Id == subjectId, ct);
                return s is null ? null : new JsonObject
                {
                    ["id"] = s.Id, ["userId"] = s.UserId, ["firstName"] = s.FirstName, ["lastName"] = s.LastName, ["position"] = s.Position,
                    ["department"] = s.Department, ["teamIds"] = JsonSerializer.SerializeToNode(s.TeamIds),
                };
            default: return null;
        }
    }

    /// <inheritdoc />
    public async Task<int> AnonymizeAsync(SubjectType type, Guid subjectId, string pseudonym, CancellationToken ct)
    {
        if (type == SubjectType.Player)
        {
            var p = await db.Players.FirstOrDefaultAsync(x => x.Id == subjectId, ct);
            if (p is null || p.Status == PlayerStatus.Anonymized) return 0;
            p.FirstName = "Анонімізовано"; p.LastName = pseudonym; p.FirstNameEn = "Anonymized"; p.LastNameEn = pseudonym;
            p.BirthDate = new DateOnly(p.BirthDate.Year, 1, 1);
            p.PassportNo = null; p.GuardianContact = null; p.PhotoObjectKey = null;
            p.Status = PlayerStatus.Anonymized;
            db.ExternalIds.RemoveRange(await db.ExternalIds.Where(x => x.PlayerId == subjectId).ToListAsync(ct));
            await db.SaveChangesAsync(ct);
            return 1;
        }
        if (type == SubjectType.Staff)
        {
            var s = await db.Staff.FirstOrDefaultAsync(x => x.Id == subjectId, ct);
            if (s is null || s.LastName == pseudonym) return 0;
            s.FirstName = "Анонімізовано"; s.LastName = pseudonym; s.UserId = null;
            db.Set<AuditChangeLogEntry>().Add(new AuditChangeLogEntry
            {
                EntityType = nameof(StaffMember), EntityId = s.Id.ToString(), Action = "Anonymized", ChangedBy = user.UserId,
                Changes = "[{\"field\":\"personalFields\",\"old\":\"***\",\"new\":\"***\"}]", Reason = user.Reason, CorrelationId = user.CorrelationId,
            });
            await db.SaveChangesAsync(ct);
            return 1;
        }
        return 0;
    }

    /// <inheritdoc />
    public async Task<Guid?> LinkedUserIdAsync(SubjectType type, Guid subjectId, CancellationToken ct) =>
        type == SubjectType.Staff ? await db.Staff.AsNoTracking().Where(x => x.Id == subjectId).Select(x => x.UserId).FirstOrDefaultAsync(ct) : null;
}
