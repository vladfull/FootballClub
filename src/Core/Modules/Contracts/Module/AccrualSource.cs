using FootballClub.Core.Modules.Contracts.Contracts;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Core.Modules.Contracts;

/// <summary>Віддає Finance контракти для місячних нарахувань; розшифровує зарплату всередині модуля Contracts.</summary>
/// <param name="db">Контекст Contracts.</param>
internal sealed class ContractAccrualSource(ContractsDbContext db) : IContractAccrualSource
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<AccruableContract>> GetAccruableAsync(DateOnly monthStart, CancellationToken ct)
    {
        var next = monthStart.AddMonths(1);
        var days = DateTime.DaysInMonth(monthStart.Year, monthStart.Month);
        var rows = await db.Contracts.AsNoTracking()
            .Where(c => (c.Status == ContractStatus.Active || c.Status == ContractStatus.Expired) && c.StartDate < next && c.EndDate >= monthStart).ToListAsync(ct);
        var res = new List<AccruableContract>();
        foreach (var c in rows)
        {
            var from = c.StartDate > monthStart ? c.StartDate : monthStart;
            var to = c.EndDate < next.AddDays(-1) ? c.EndDate : next.AddDays(-1);
            var covered = to.DayNumber - from.DayNumber + 1;
            if (covered <= 0 || c.Salary <= 0) continue;
            res.Add(new AccruableContract(c.Id, c.PartyType.ToString(), c.PartyId, Math.Round(c.Salary * covered / days, 2), c.Currency));
        }
        return res;
    }
}
