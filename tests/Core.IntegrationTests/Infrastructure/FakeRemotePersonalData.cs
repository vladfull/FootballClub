using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using FootballClub.Core.Modules.Privacy;

namespace FootballClub.Core.IntegrationTests.Infrastructure;

/// <summary>Підміна клієнта Ticketing/Identity у тестах Core: тримає «вболівальників» і запам'ятовує виклики анонімізації.</summary>
public sealed class FakeRemotePersonalData : IRemotePersonalData
{
    /// <summary>Відомі вболівальники: id → пошта.</summary>
    public ConcurrentDictionary<Guid, string> Fans { get; } = new();

    /// <summary>Вболівальники, яких фіктивний Ticketing вважає неактивними.</summary>
    public ConcurrentBag<Guid> Inactive { get; } = [];

    /// <summary>Викликані анонімізації: (сервіс, id, псевдонім).</summary>
    public ConcurrentQueue<(string Service, Guid Id, string Pseudonym)> Anonymized { get; } = new();

    /// <inheritdoc />
    public Task<JsonObject?> ExportTicketingAsync(Guid fanId, CancellationToken ct) =>
        Task.FromResult(Fans.TryGetValue(fanId, out var e) ? new JsonObject { ["profile"] = new JsonObject { ["email"] = e }, ["orders"] = new JsonArray() } : null);

    /// <inheritdoc />
    public Task<JsonObject?> ExportIdentityAsync(Guid userId, CancellationToken ct) =>
        Task.FromResult(Fans.TryGetValue(userId, out var e) ? new JsonObject { ["account"] = new JsonObject { ["email"] = e } } : null);

    /// <inheritdoc />
    public Task<int> AnonymizeTicketingAsync(Guid fanId, string pseudonym, CancellationToken ct)
    { Anonymized.Enqueue(("ticketing", fanId, pseudonym)); Fans[fanId] = $"{pseudonym}@anonymized.invalid"; return Task.FromResult(1); }

    /// <inheritdoc />
    public Task<int> AnonymizeIdentityAsync(Guid userId, string pseudonym, CancellationToken ct)
    { Anonymized.Enqueue(("identity", userId, pseudonym)); return Task.FromResult(1); }

    /// <inheritdoc />
    public Task<IReadOnlyList<Guid>> InactiveFansAsync(DateTimeOffset before, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Guid>>(Inactive.Where(i => !Anonymized.Any(a => a.Service == "ticketing" && a.Id == i)).ToList());
}
