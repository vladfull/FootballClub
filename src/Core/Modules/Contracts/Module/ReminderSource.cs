using FootballClub.BuildingBlocks.Web;
using FootballClub.Core.Modules.Notifications.Contracts;
using FootballClub.Core.Modules.Team.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>Події контрактів і трансферних вікон для нагадувань.</summary>
/// <param name="db">Контекст Contracts.</param>
/// <param name="players">Довідник гравців Team.</param>
internal sealed class ContractsReminderSource(ContractsDbContext db, IPlayerDirectory players) : IReminderSource
{
    /// <summary>Адресати нагадування про контракт: Legal, SportingDirector, HR, Finance.</summary>
    internal static readonly string[] ContractRoles = [Roles.Legal, Roles.SportingDirector, Roles.HR, Roles.Finance];
    /// <summary>Адресати нагадування про закриття вікна: Legal, SportingDirector, Finance.</summary>
    internal static readonly string[] WindowRoles = [Roles.Legal, Roles.SportingDirector, Roles.Finance];
    /// <summary>Адресати нагадування про строк реєстрації: Legal, SportingDirector.</summary>
    internal static readonly string[] RegistrationRoles = [Roles.Legal, Roles.SportingDirector];

    /// <inheritdoc />
    public async Task<IReadOnlyList<ReminderTarget>> GetTargetsAsync(DateOnly today, int maxDays, CancellationToken ct)
    {
        var limit = today.AddDays(maxDays);
        var res = new List<ReminderTarget>();
        var contracts = await db.Contracts.AsNoTracking().Where(c => c.Status == ContractStatus.Active && c.EndDate >= today && c.EndDate <= limit).ToListAsync(ct);
        var names = (await players.GetManyAsync(contracts.Where(c => c.PartyType == PartyType.Player).Select(c => c.PartyId).Distinct().ToList(), ct)).ToDictionary(p => p.Id, p => p.FullName);
        foreach (var c in contracts)
            res.Add(new(ReminderKind.ContractExpiry, c.Id, c.EndDate, c.PartyType == PartyType.Player ? names.GetValueOrDefault(c.PartyId, "—") : "Staff", ContractRoles));
        foreach (var w in await db.Windows.AsNoTracking().Where(w => (w.ClosesAt >= today && w.ClosesAt <= limit) || (w.RegistrationDeadline >= today && w.RegistrationDeadline <= limit)).ToListAsync(ct))
        {
            if (w.ClosesAt >= today && w.ClosesAt <= limit) res.Add(new(ReminderKind.TransferDeadline, w.Id, w.ClosesAt, w.Name, WindowRoles));
            if (w.RegistrationDeadline >= today && w.RegistrationDeadline <= limit) res.Add(new(ReminderKind.RegistrationDeadline, w.Id, w.RegistrationDeadline, w.Name, RegistrationRoles));
        }
        return res;
    }
}
