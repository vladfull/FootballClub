using FootballClub.BuildingBlocks.Domain;

namespace FootballClub.Ticketing.Venue;

/// <summary>Стадіон.</summary>
public sealed class Stadium
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Назва.</summary>
    public string Name { get; set; } = "";
    /// <summary>Місто.</summary>
    public string? City { get; set; }
    /// <summary>Чи це домашній стадіон клубу: на ньому створюються події продажу з матчів Core.</summary>
    public bool IsHome { get; set; }
}

/// <summary>Сектор стадіону.</summary>
public sealed class Sector
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Стадіон.</summary>
    public Guid StadiumId { get; set; }
    /// <summary>Код сектора (унікальний у межах стадіону), напр. <c>A1</c>.</summary>
    public string Code { get; set; } = "";
    /// <summary>Назва для відображення.</summary>
    public string Name { get; set; } = "";
    /// <summary>Чи це сектор гостьових вболівальників.</summary>
    public bool IsAwayFans { get; set; }
}

/// <summary>Місце у секторі.</summary>
public sealed class Seat
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Сектор.</summary>
    public Guid SectorId { get; set; }
    /// <summary>Ряд.</summary>
    public int Row { get; set; }
    /// <summary>Номер місця в ряду.</summary>
    public int Number { get; set; }
    /// <summary>Чи місце доступне для маломобільних відвідувачів.</summary>
    public bool IsAccessible { get; set; }
}

/// <summary>Статус розпродажу події.</summary>
public enum SaleEventStatus
{
    /// <summary>Чернетка: продаж ще не відкрито.</summary>
    Draft,
    /// <summary>Продаж відкрито.</summary>
    Open,
    /// <summary>Продаж призупинено.</summary>
    Paused,
    /// <summary>Продаж закрито.</summary>
    Closed,
    /// <summary>Матч перенесено.</summary>
    Postponed,
    /// <summary>Матч скасовано.</summary>
    Cancelled
}

/// <summary>Розрахунок ліміту продажу.</summary>
public static class SaleLimits
{
    /// <summary>
    /// <c>sale_limit = min(сума місткості відкритих секторів, shelter_capacity)</c>; ніколи не перевищує <c>shelter_capacity</c>.
    /// </summary>
    /// <param name="openSectorCapacities">Місткості відкритих секторів.</param>
    /// <param name="shelterCapacity">Допустима кількість людей за актом укриття.</param>
    public static int Calculate(IEnumerable<int> openSectorCapacities, int shelterCapacity) =>
        Math.Max(0, Math.Min(openSectorCapacities.Sum(), shelterCapacity));
}

/// <summary>Подія продажу — розпродаж квитків на один матч.</summary>
public sealed class SaleEvent
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Матч у Core (без FK: сервіси незалежні).</summary>
    public Guid MatchId { get; set; }
    /// <summary>Стадіон.</summary>
    public Guid StadiumId { get; set; }
    /// <summary>Змагання (копія з події Core для показу без запиту до Core).</summary>
    public string Competition { get; set; } = "";
    /// <summary>Суперник.</summary>
    public string Opponent { get; set; } = "";
    /// <summary>Поточний час початку матчу.</summary>
    public DateTimeOffset KickoffAt { get; set; }
    /// <summary>Статус.</summary>
    public SaleEventStatus Status { get; set; } = SaleEventStatus.Draft;
    /// <summary>Чи продаж призупинено через призупинення матчу (щоб відновити з матчем).</summary>
    public bool PausedByMatch { get; set; }
    /// <summary>Початок продажу.</summary>
    public DateTimeOffset? OpensAt { get; set; }
    /// <summary>Завершення продажу.</summary>
    public DateTimeOffset? ClosesAt { get; set; }
    /// <summary>Кількість людей, дозволена актом укриття.</summary>
    public int ShelterCapacity { get; set; }
    /// <summary>Обчислений ліміт продажу.</summary>
    public int SaleLimit { get; set; }
    /// <summary>До якого моменту діє пріоритет членів клубу (TZ 21).</summary>
    public DateTimeOffset? MemberPriorityUntil { get; set; }
    /// <summary>Нова дата перенесеного матчу, якщо відома.</summary>
    public DateTimeOffset? PostponedTo { get; set; }
    /// <summary>Версія рядка (xmin).</summary>
    public uint Version { get; set; }

    /// <summary>Чи можна змінювати налаштування (не Postponed/Cancelled/Closed).</summary>
    public bool IsEditable => Status is SaleEventStatus.Draft or SaleEventStatus.Open or SaleEventStatus.Paused;

    /// <summary>Відкриває продаж; потрібні ліміт &gt; 0.</summary>
    public Result Open()
    {
        if (Status is not (SaleEventStatus.Draft or SaleEventStatus.Paused or SaleEventStatus.Closed))
            return Result.Failure(Error.Unprocessable("ticketing.sale_event.invalid_transition", $"Не можна відкрити продаж зі стану {Status}"));
        if (SaleLimit <= 0) return Result.Failure(Error.Unprocessable("ticketing.sale_event.no_capacity", "Немає відкритих секторів або ліміт дорівнює нулю"));
        Status = SaleEventStatus.Open; PausedByMatch = false;
        return Result.Success();
    }

    /// <summary>Призупиняє продаж.</summary>
    public Result Pause()
    {
        if (Status != SaleEventStatus.Open) return Result.Failure(Error.Unprocessable("ticketing.sale_event.invalid_transition", $"Не можна призупинити продаж зі стану {Status}"));
        Status = SaleEventStatus.Paused;
        return Result.Success();
    }

    /// <summary>Закриває продаж.</summary>
    public Result Close()
    {
        if (Status is not (SaleEventStatus.Open or SaleEventStatus.Paused or SaleEventStatus.Draft))
            return Result.Failure(Error.Unprocessable("ticketing.sale_event.invalid_transition", $"Не можна закрити продаж зі стану {Status}"));
        Status = SaleEventStatus.Closed;
        return Result.Success();
    }
}

/// <summary>Сектор, що бере участь у продажу події; може бути закритий.</summary>
public sealed class SaleSector
{
    /// <summary>Подія продажу.</summary>
    public Guid SaleEventId { get; set; }
    /// <summary>Сектор.</summary>
    public Guid SectorId { get; set; }
    /// <summary>Чи відкритий сектор для продажу.</summary>
    public bool IsOpen { get; set; } = true;
}

/// <summary>Цінова категорія події.</summary>
public sealed class PriceCategory
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Подія продажу.</summary>
    public Guid SaleEventId { get; set; }
    /// <summary>Назва категорії.</summary>
    public string Name { get; set; } = "";
    /// <summary>Ціна квитка, UAH.</summary>
    public decimal Price { get; set; }
}

/// <summary>Призначення цінової категорії сектору в межах події (таблиця <c>seat_prices</c>).</summary>
public sealed class SeatPrice
{
    /// <summary>Подія продажу.</summary>
    public Guid SaleEventId { get; set; }
    /// <summary>Сектор.</summary>
    public Guid SectorId { get; set; }
    /// <summary>Цінова категорія.</summary>
    public Guid PriceCategoryId { get; set; }
}
