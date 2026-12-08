using System.Text.Json.Nodes;
using FootballClub.Core.Modules.Privacy.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Training;

/// <summary>Показники навантаження гравця в експорті; після анонімізації гравця вони лишаються як знеособлена статистика.</summary>
/// <param name="db">Контекст Training.</param>
internal sealed class TrainingPrivacyContributor(TrainingDbContext db) : IPersonalDataContributor
{
    /// <inheritdoc />
    public string Section => "training";

    /// <inheritdoc />
    public bool IsMedical => false;

    /// <inheritdoc />
    public async Task<JsonObject?> ExportAsync(SubjectType type, Guid subjectId, CancellationToken ct)
    {
        if (type != SubjectType.Player) return null;
        var rows = await db.LoadMetrics.AsNoTracking().Where(m => m.PlayerId == subjectId).OrderBy(m => m.Date).ToListAsync(ct);
        return new JsonObject
        {
            ["loadMetrics"] = new JsonArray(rows.Select(m => (JsonNode)new JsonObject
            {
                ["date"] = m.Date.ToString("yyyy-MM-dd"), ["sessionType"] = m.SessionType, ["durationMin"] = m.DurationMin, ["totalDistanceM"] = m.TotalDistanceM,
                ["playerLoad"] = m.PlayerLoad, ["rpe"] = m.Rpe, ["sessionLoad"] = m.SessionLoad,
            }).ToArray()),
        };
    }

    /// <inheritdoc />
    public Task<int> AnonymizeAsync(SubjectType type, Guid subjectId, string pseudonym, CancellationToken ct) => Task.FromResult(0);
}
