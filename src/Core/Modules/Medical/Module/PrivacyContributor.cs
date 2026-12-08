using System.Text.Json.Nodes;
using FootballClub.Core.Modules.Privacy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Medical;

/// <summary>
/// Медичний розділ експорту: додається в архів лише після підтвердження користувачем ролі Medical. Медичні записи append-only
/// і зберігаються за вимогами обліку медичної документації — вони лишаються прив'язаними до вже анонімізованого гравця.
/// </summary>
/// <param name="db">Контекст Medical.</param>
internal sealed class MedicalPrivacyContributor(MedicalDbContext db) : IPersonalDataContributor
{
    /// <inheritdoc />
    public string Section => "medical";

    /// <inheritdoc />
    public bool IsMedical => true;

    /// <inheritdoc />
    public async Task<JsonObject?> ExportAsync(SubjectType type, Guid subjectId, CancellationToken ct)
    {
        if (type != SubjectType.Player) return null;
        var card = await db.Cards.AsNoTracking().FirstOrDefaultAsync(c => c.PlayerId == subjectId, ct);
        var cases = await db.Cases.AsNoTracking().Where(c => c.PlayerId == subjectId).OrderBy(c => c.OpenedAt).ToListAsync(ct);
        var records = await db.Records.AsNoTracking().Where(r => r.PlayerId == subjectId).OrderBy(r => r.RecordedAt).ToListAsync(ct);
        var clr = await db.Clearances.AsNoTracking().FirstOrDefaultAsync(c => c.PlayerId == subjectId, ct);
        return new JsonObject
        {
            ["card"] = card is null ? null : new JsonObject { ["bloodType"] = card.BloodType, ["allergies"] = card.Allergies, ["chronicConditions"] = card.ChronicConditions },
            ["cases"] = new JsonArray(cases.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["openedAt"] = c.OpenedAt, ["closedAt"] = c.ClosedAt, ["type"] = c.CaseType.ToString(), ["bodyArea"] = c.BodyArea,
                ["severity"] = c.Severity.ToString(), ["diagnosis"] = c.Diagnosis, ["mechanism"] = c.Mechanism, ["status"] = c.Status.ToString(), ["expectedReturnDate"] = c.ExpectedReturnDate?.ToString("yyyy-MM-dd"),
            }).ToArray()),
            ["records"] = new JsonArray(records.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Id, ["caseId"] = r.CaseId, ["type"] = r.RecordType.ToString(), ["recordedAt"] = r.RecordedAt, ["clinicalNotes"] = r.ClinicalNotes, ["voided"] = r.VoidedAt is not null,
            }).ToArray()),
            ["clearance"] = clr is null ? null : new JsonObject { ["status"] = clr.Status.ToString(), ["restrictions"] = clr.Restrictions, ["changedAt"] = clr.ChangedAt },
        };
    }

    /// <inheritdoc />
    public Task<int> AnonymizeAsync(SubjectType type, Guid subjectId, string pseudonym, CancellationToken ct) => Task.FromResult(0);
}
