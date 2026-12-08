using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing.Venue;

/// <summary>Демо-дані Ticketing для локальної розробки: стадіон на 25 000 місць, 10 секторів.</summary>
public static class TicketingDevSeeder
{
    /// <summary>Кількість секторів демо-стадіону.</summary>
    public const int SectorCount = 10;
    /// <summary>Рядів у секторі.</summary>
    public const int Rows = 25;
    /// <summary>Місць у ряду (10 × 25 × 100 = 25 000).</summary>
    public const int SeatsPerRow = 100;

    /// <summary>Створює стадіон «Арена», якщо стадіонів ще немає; повторний запуск нічого не змінює.</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task SeedAsync(TicketingDb db, CancellationToken ct = default)
    {
        if (await db.Stadiums.AnyAsync(ct)) return;
        var st = new Stadium { Name = "Арена", City = "Київ", IsHome = true };
        db.Stadiums.Add(st);
        var sectors = Enumerable.Range(0, SectorCount).Select(i => new Sector
        {
            StadiumId = st.Id, Code = ((char)('A' + i)).ToString(), Name = $"Сектор {(char)('A' + i)}", IsAwayFans = i == SectorCount - 1,
        }).ToList();
        db.Sectors.AddRange(sectors);
        await db.SaveChangesAsync(ct);
        foreach (var s in sectors)
        {
            var seats = new List<Seat>(Rows * SeatsPerRow);
            for (var r = 1; r <= Rows; r++)
                for (var n = 1; n <= SeatsPerRow; n++) seats.Add(new Seat { SectorId = s.Id, Row = r, Number = n, IsAccessible = r == 1 && n <= 4 });
            db.Seats.AddRange(seats);
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
    }
}
