using System.Text.Json.Nodes;
using FootballClub.Core.Modules.Privacy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>
/// Контракти суб'єкта в експорті і строки зберігання: контракти — бухгалтерські документи, тому не анонімізуються
/// (прив'язані лише до вже анонімізованого суб'єкта); кандидати на анонімізацію — сторони, чиї контракти завершилися давно.
/// </summary>
/// <param name="db">Контекст Contracts.</param>
internal sealed class ContractsPrivacyContributor(ContractsDbContext db) : IPersonalDataContributor, IRetentionSource
{
    /// <inheritdoc />
    public string Section => "contracts";

    /// <inheritdoc />
    public bool IsMedical => false;

    /// <inheritdoc />
    public async Task<JsonObject?> ExportAsync(SubjectType type, Guid subjectId, CancellationToken ct)
    {
        if (type == SubjectType.Fan) return null;
        var party = type == SubjectType.Player ? PartyType.Player : PartyType.Staff;
        var rows = await db.Contracts.AsNoTracking().Where(c => c.PartyType == party && c.PartyId == subjectId).OrderBy(c => c.StartDate).ToListAsync(ct);
        var arr = new JsonArray();
        foreach (var c in rows)
            arr.Add(new JsonObject
            {
                ["id"] = c.Id, ["type"] = c.ContractType.ToString(), ["startDate"] = c.StartDate.ToString("yyyy-MM-dd"), ["endDate"] = c.EndDate.ToString("yyyy-MM-dd"),
                ["salary"] = c.Salary, ["currency"] = c.Currency, ["bonusTerms"] = c.BonusTerms, ["status"] = c.Status.ToString(),
            });
        return new JsonObject { ["contracts"] = arr };
    }

    /// <inheritdoc />
    public Task<int> AnonymizeAsync(SubjectType type, Guid subjectId, string pseudonym, CancellationToken ct) => Task.FromResult(0);

    /// <inheritdoc />
    public async Task<IReadOnlyList<RetentionCandidate>> ExpiredAsync(DateOnly cutoff, CancellationToken ct)
    {
        var groups = await db.Contracts.AsNoTracking().Where(c => c.Status != ContractStatus.Draft)
            .GroupBy(c => new { c.PartyType, c.PartyId }).Select(g => new { g.Key.PartyType, g.Key.PartyId, Last = g.Max(c => c.EndDate) })
            .Where(g => g.Last < cutoff).ToListAsync(ct);
        return groups.Select(g => new RetentionCandidate(g.PartyType == PartyType.Player ? SubjectType.Player : SubjectType.Staff, g.PartyId)).ToList();
    }
}
