using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing.Venue;

/// <summary>Спільна логіка подій продажу: перерахунок ліміту.</summary>
public static class SaleEventService
{
    /// <summary>
    /// Перераховує <see cref="SaleEvent.SaleLimit"/> = min(сума місць відкритих секторів, <c>shelter_capacity</c>);
    /// змінює лише сутність, збереження — на виклику.
    /// </summary>
    /// <param name="db">Контекст.</param>
    /// <param name="ev">Подія продажу.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task RecalculateLimitAsync(TicketingDb db, SaleEvent ev, CancellationToken ct)
    {
        var sectors = await db.SaleSectors.Where(x => x.SaleEventId == ev.Id).ToListAsync(ct);
        var open = sectors.Where(x => x.IsOpen).Select(x => x.SectorId).ToList();
        var counts = await db.Seats.Where(s => open.Contains(s.SectorId)).GroupBy(s => s.SectorId).Select(g => g.Count()).ToListAsync(ct);
        var caps = counts;
        ev.SaleLimit = SaleLimits.Calculate(caps, ev.ShelterCapacity);
    }
}
