using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing.Venue;

/// <summary>Подія продажу у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="MatchId">Матч Core.</param>
/// <param name="StadiumId">Стадіон.</param>
/// <param name="Competition">Змагання.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Час початку.</param>
/// <param name="Status">Статус продажу.</param>
/// <param name="OpensAt">Початок продажу.</param>
/// <param name="ClosesAt">Завершення продажу.</param>
/// <param name="ShelterCapacity">Місткість за актом укриття.</param>
/// <param name="SaleLimit">Ліміт продажу.</param>
/// <param name="MemberPriorityUntil">Кінець пріоритету членів клубу.</param>
/// <param name="PostponedTo">Нова дата перенесеного матчу.</param>
/// <param name="MinPrice">Мінімальна ціна квитка.</param>
/// <param name="Version">Версія для оптимістичного блокування.</param>
public sealed record SaleEventDto(Guid Id, Guid MatchId, Guid StadiumId, string Competition, string Opponent, DateTimeOffset KickoffAt,
    SaleEventStatus Status, DateTimeOffset? OpensAt, DateTimeOffset? ClosesAt, int ShelterCapacity, int SaleLimit,
    DateTimeOffset? MemberPriorityUntil, DateTimeOffset? PostponedTo, decimal? MinPrice, uint Version);

/// <summary>Тіло створення події продажу вручну.</summary>
/// <param name="MatchId">Матч Core.</param>
/// <param name="StadiumId">Стадіон.</param>
/// <param name="Competition">Змагання.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Час початку.</param>
/// <param name="ShelterCapacity">Місткість за актом укриття (за замовчуванням — усі місця).</param>
public sealed record CreateSaleEventRequest(Guid MatchId, Guid StadiumId, string? Competition, string? Opponent, DateTimeOffset KickoffAt, int? ShelterCapacity);

/// <summary>Відкриття/закриття сектора для продажу.</summary>
/// <param name="SectorId">Сектор.</param>
/// <param name="IsOpen">Чи відкритий.</param>
public sealed record SaleSectorRequest(Guid SectorId, bool IsOpen);

/// <summary>Тіло зміни налаштувань події продажу.</summary>
/// <param name="Version">Версія події.</param>
/// <param name="ShelterCapacity">Місткість за актом укриття.</param>
/// <param name="OpensAt">Початок продажу.</param>
/// <param name="ClosesAt">Завершення продажу.</param>
/// <param name="MemberPriorityUntil">Кінець пріоритету членів клубу.</param>
/// <param name="Sectors">Зміни відкритості секторів.</param>
public sealed record PatchSaleEventRequest(uint? Version, int? ShelterCapacity, DateTimeOffset? OpensAt, DateTimeOffset? ClosesAt,
    DateTimeOffset? MemberPriorityUntil, List<SaleSectorRequest>? Sectors);

/// <summary>Цінова категорія в запиті.</summary>
/// <param name="Name">Назва.</param>
/// <param name="Price">Ціна, UAH.</param>
public sealed record PriceCategoryRequest(string Name, decimal Price);

/// <summary>Призначення категорії сектору.</summary>
/// <param name="SectorId">Сектор.</param>
/// <param name="Category">Назва категорії.</param>
public sealed record SectorPriceRequest(Guid SectorId, string Category);

/// <summary>Тіло встановлення цін події.</summary>
/// <param name="Categories">Цінові категорії.</param>
/// <param name="Sectors">Призначення секторам.</param>
public sealed record SetPricesRequest(List<PriceCategoryRequest> Categories, List<SectorPriceRequest> Sectors);

/// <summary>Сектор на схемі стадіону (публічний огляд).</summary>
/// <param name="SectorId">Сектор.</param>
/// <param name="Code">Код.</param>
/// <param name="Name">Назва.</param>
/// <param name="IsAwayFans">Сектор гостей.</param>
/// <param name="IsOpen">Відкритий для продажу.</param>
/// <param name="Capacity">Кількість місць.</param>
/// <param name="Available">Вільних місць.</param>
/// <param name="Category">Цінова категорія.</param>
/// <param name="Price">Ціна.</param>
public sealed record SeatMapSector(Guid SectorId, string Code, string Name, bool IsAwayFans, bool IsOpen, int Capacity, int Available, string? Category, decimal? Price);

/// <summary>Місце на схемі сектора.</summary>
/// <param name="SeatId">Місце.</param>
/// <param name="Row">Ряд.</param>
/// <param name="Number">Номер.</param>
/// <param name="IsAccessible">Для маломобільних відвідувачів.</param>
/// <param name="Status">Стан: <c>Available</c>, <c>Held</c>, <c>Sold</c>.</param>
public sealed record SeatMapSeat(Guid SeatId, int Row, int Number, bool IsAccessible, string Status);

/// <summary>Ендпоїнти подій продажу. Перегляд — анонімно; зміни — менеджер квитків.</summary>
public static class SaleEventEndpoints
{
    /// <summary>Мапить ендпоїнти під <c>/api/v1/ticketing/sale-events</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapSaleEventEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/ticketing/sale-events");

        g.MapGet("", async (HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var admin = http.User.IsInRole(Roles.TicketManager) || http.User.RolesOf().Contains(Roles.TicketManager);
            var q = db.SaleEvents.AsNoTracking().AsQueryable();
            if (!admin) q = q.Where(e => e.Status != SaleEventStatus.Draft);
            var list = await q.OrderBy(e => e.KickoffAt).ToListAsync(ct);
            return Results.Ok(await ToDtosAsync(db, list, ct));
        });

        g.MapGet("{id:guid}", async (Guid id, HttpContext http, TicketingDb db, CancellationToken ct) =>
        {
            var e = await db.SaleEvents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
            var admin = http.User.RolesOf().Contains(Roles.TicketManager);
            if (e is null || (e.Status == SaleEventStatus.Draft && !admin)) return NotFound();
            return Results.Ok((await ToDtosAsync(db, [e], ct))[0]);
        });

        g.MapPost("", async (CreateSaleEventRequest r, TicketingDb db, CancellationToken ct) =>
        {
            if (!await db.Stadiums.AnyAsync(s => s.Id == r.StadiumId, ct)) return ApiResults.Problem(Error.NotFound("ticketing.stadium.not_found", "Стадіон не знайдено"));
            if (await db.SaleEvents.AnyAsync(e => e.MatchId == r.MatchId, ct)) return ApiResults.Problem(Error.Conflict("ticketing.sale_event.exists", "Для матчу вже є подія продажу"));
            var ev = await SaleEventFactory.CreateAsync(db, r.StadiumId, r.MatchId, r.Competition ?? "", r.Opponent ?? "", r.KickoffAt, r.ShelterCapacity, ct);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/ticketing/sale-events/{ev.Id}", (await ToDtosAsync(db, [ev], ct))[0]);
        }).RequireAuthorization(Policies.TicketingAdmin);

        g.MapPatch("{id:guid}", async (Guid id, PatchSaleEventRequest r, TicketingDb db, CancellationToken ct) =>
        {
            var ev = await db.SaleEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
            if (ev is null) return NotFound();
            if (r.Version is not null && r.Version != ev.Version) return Concurrency();
            if (!ev.IsEditable) return ApiResults.Problem(Error.Unprocessable("ticketing.sale_event.not_editable", $"Подію у стані {ev.Status} змінювати не можна"));
            if (r.ShelterCapacity is < 0) return ApiResults.Problem(Error.Validation("ticketing.sale_event.invalid_shelter", "Місткість укриття не може бути від'ємною"));
            if (r.ShelterCapacity is not null) ev.ShelterCapacity = r.ShelterCapacity.Value;
            if (r.OpensAt is not null) ev.OpensAt = r.OpensAt;
            if (r.ClosesAt is not null) ev.ClosesAt = r.ClosesAt;
            if (r.MemberPriorityUntil is not null) ev.MemberPriorityUntil = r.MemberPriorityUntil;
            if (ev.OpensAt is not null && ev.ClosesAt is not null && ev.ClosesAt <= ev.OpensAt)
                return ApiResults.Problem(Error.Validation("ticketing.sale_event.invalid_period", "Завершення продажу має бути пізніше за початок"));
            if (r.Sectors is not null)
            {
                var ss = await db.SaleSectors.Where(s => s.SaleEventId == id).ToListAsync(ct);
                foreach (var x in r.Sectors)
                {
                    var s = ss.FirstOrDefault(y => y.SectorId == x.SectorId);
                    if (s is null) return ApiResults.Problem(Error.Validation("ticketing.sale_event.unknown_sector", "Сектор не належить стадіону події"));
                    s.IsOpen = x.IsOpen;
                }
            }
            await SaleEventService.RecalculateLimitAsync(db, ev, ct);
            if (ev.Status == SaleEventStatus.Open && ev.SaleLimit <= 0) return ApiResults.Problem(Error.Unprocessable("ticketing.sale_event.no_capacity", "Відкритий продаж не може мати нульовий ліміт"));
            return await SaveAsync(db, ev, ct);
        }).RequireAuthorization(Policies.TicketingAdmin);

        g.MapPut("{id:guid}/prices", async (Guid id, SetPricesRequest r, TicketingDb db, CancellationToken ct) =>
        {
            var ev = await db.SaleEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
            if (ev is null) return NotFound();
            if (!ev.IsEditable) return ApiResults.Problem(Error.Unprocessable("ticketing.sale_event.not_editable", $"Подію у стані {ev.Status} змінювати не можна"));
            if (r.Categories is null || r.Categories.Count == 0 || r.Categories.Any(c => string.IsNullOrWhiteSpace(c.Name) || c.Price <= 0))
                return ApiResults.Problem(Error.Validation("ticketing.prices.invalid_category", "Категорії мають мати назву та додатну ціну"));
            if (r.Categories.Select(c => c.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != r.Categories.Count)
                return ApiResults.Problem(Error.Validation("ticketing.prices.duplicate_category", "Назви категорій мають бути унікальними"));
            var sectorIds = await db.SaleSectors.Where(s => s.SaleEventId == id).Select(s => s.SectorId).ToListAsync(ct);
            var map = r.Sectors ?? [];
            if (map.Any(m => !sectorIds.Contains(m.SectorId) || !r.Categories.Any(c => c.Name.Trim().Equals(m.Category?.Trim(), StringComparison.OrdinalIgnoreCase))))
                return ApiResults.Problem(Error.Validation("ticketing.prices.invalid_assignment", "Невідомий сектор або категорія"));
            if (sectorIds.Any(s => map.All(m => m.SectorId != s)))
                return ApiResults.Problem(Error.Validation("ticketing.prices.sector_without_price", "Для кожного сектора події має бути ціна"));
            await db.SeatPrices.Where(p => p.SaleEventId == id).ExecuteDeleteAsync(ct);
            await db.PriceCategories.Where(p => p.SaleEventId == id).ExecuteDeleteAsync(ct);
            var cats = r.Categories.Select(c => new PriceCategory { SaleEventId = id, Name = c.Name.Trim(), Price = c.Price }).ToList();
            db.PriceCategories.AddRange(cats);
            db.SeatPrices.AddRange(map.Select(m => new SeatPrice
            {
                SaleEventId = id, SectorId = m.SectorId,
                PriceCategoryId = cats.First(c => c.Name.Equals(m.Category.Trim(), StringComparison.OrdinalIgnoreCase)).Id,
            }));
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        }).RequireAuthorization(Policies.TicketingAdmin);

        Transition(g, "open", e => e.Open());
        Transition(g, "pause", e => e.Pause());
        Transition(g, "close", e => e.Close());

        g.MapGet("{id:guid}/seat-map", async (Guid id, TicketingDb db, Sales.ISeatHoldStore holds, CancellationToken ct) =>
        {
            var ev = await db.SaleEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.Status != SaleEventStatus.Draft, ct);
            if (ev is null) return NotFound();
            var rows = await (from ss in db.SaleSectors where ss.SaleEventId == id
                              join s in db.Sectors on ss.SectorId equals s.Id
                              join sp in db.SeatPrices.Where(p => p.SaleEventId == id) on s.Id equals sp.SectorId into sps
                              from sp in sps.DefaultIfEmpty()
                              join pc in db.PriceCategories on sp.PriceCategoryId equals pc.Id into pcs
                              from pc in pcs.DefaultIfEmpty()
                              orderby s.Code
                              select new { s, ss.IsOpen, Cap = db.Seats.Count(x => x.SectorId == s.Id), Cat = pc.Name, Price = (decimal?)pc.Price }).ToListAsync(ct);
            var unavailable = await SeatInventory.UnavailableCountBySectorAsync(db, holds, id, ct);
            return Results.Ok(rows.Select(r => new SeatMapSector(r.s.Id, r.s.Code, r.s.Name, r.s.IsAwayFans, r.IsOpen, r.Cap,
                r.IsOpen ? Math.Max(0, r.Cap - unavailable.GetValueOrDefault(r.s.Id)) : 0, r.Cat, r.Price)));
        });

        g.MapGet("{id:guid}/seat-map/{sectorCode}", async (Guid id, string sectorCode, TicketingDb db, Sales.ISeatHoldStore holds, CancellationToken ct) =>
        {
            var ev = await db.SaleEvents.AsNoTracking().FirstOrDefaultAsync(e => e.Id == id && e.Status != SaleEventStatus.Draft, ct);
            if (ev is null) return NotFound();
            var sector = await (from ss in db.SaleSectors where ss.SaleEventId == id
                                join s in db.Sectors on ss.SectorId equals s.Id where s.Code == sectorCode.ToUpperInvariant() select s).FirstOrDefaultAsync(ct);
            if (sector is null) return ApiResults.Problem(Error.NotFound("ticketing.sector.not_found", "Сектор не знайдено"));
            var seats = await db.Seats.AsNoTracking().Where(s => s.SectorId == sector.Id).OrderBy(s => s.Row).ThenBy(s => s.Number).ToListAsync(ct);
            var st = await SeatInventory.StatusesAsync(db, holds, id, sector.Id, ct);
            return Results.Ok(seats.Select(s => new SeatMapSeat(s.Id, s.Row, s.Number, s.IsAccessible, st.GetValueOrDefault(s.Id, "Available"))));
        });
    }

    private static void Transition(RouteGroupBuilder g, string name, Func<SaleEvent, Result> action) =>
        g.MapPost("{id:guid}/" + name, async (Guid id, TicketingDb db, CancellationToken ct) =>
        {
            var ev = await db.SaleEvents.FirstOrDefaultAsync(e => e.Id == id, ct);
            if (ev is null) return NotFound();
            await SaleEventService.RecalculateLimitAsync(db, ev, ct);
            var r = action(ev);
            if (r.IsFailure) return ApiResults.Problem(r.Error!);
            return await SaveAsync(db, ev, ct);
        }).RequireAuthorization(Policies.TicketingAdmin);

    private static async Task<IResult> SaveAsync(TicketingDb db, SaleEvent ev, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Concurrency(); }
        await db.Entry(ev).ReloadAsync(ct);
        return Results.Ok((await ToDtosAsync(db, [ev], ct))[0]);
    }

    private static IResult NotFound() => ApiResults.Problem(Error.NotFound("ticketing.sale_event.not_found", "Подію продажу не знайдено"));
    private static IResult Concurrency() => ApiResults.Problem(Error.Conflict("ticketing.sale_event.concurrency", "Подію змінено іншим користувачем; оновіть сторінку"));

    private static async Task<List<SaleEventDto>> ToDtosAsync(TicketingDb db, List<SaleEvent> list, CancellationToken ct)
    {
        var ids = list.Select(e => e.Id).ToList();
        var min = await (from sp in db.SeatPrices.Where(p => ids.Contains(p.SaleEventId))
                         join pc in db.PriceCategories on sp.PriceCategoryId equals pc.Id
                         group pc.Price by sp.SaleEventId into x select new { x.Key, Min = x.Min() }).ToDictionaryAsync(x => x.Key, x => x.Min, ct);
        return list.Select(e => new SaleEventDto(e.Id, e.MatchId, e.StadiumId, e.Competition, e.Opponent, e.KickoffAt, e.Status, e.OpensAt, e.ClosesAt,
            e.ShelterCapacity, e.SaleLimit, e.MemberPriorityUntil, e.PostponedTo, min.TryGetValue(e.Id, out var m) ? m : null, e.Version)).ToList();
    }
}

/// <summary>Створення події продажу з типовими налаштуваннями.</summary>
public static class SaleEventFactory
{
    /// <summary>
    /// Створює подію продажу: усі сектори стадіону (гостьові — закриті), категорія «Standard» з ціною за замовчуванням,
    /// <c>shelter_capacity</c> за замовчуванням = кількість усіх місць; ліміт перераховується. Збереження — на виклику.
    /// </summary>
    /// <param name="db">Контекст.</param>
    /// <param name="stadiumId">Стадіон.</param>
    /// <param name="matchId">Матч Core.</param>
    /// <param name="competition">Змагання.</param>
    /// <param name="opponent">Суперник.</param>
    /// <param name="kickoffAt">Час початку.</param>
    /// <param name="shelter">Місткість укриття; <c>null</c> — усі місця.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task<SaleEvent> CreateAsync(TicketingDb db, Guid stadiumId, Guid matchId, string competition, string opponent,
        DateTimeOffset kickoffAt, int? shelter, CancellationToken ct)
    {
        var sectors = await db.Sectors.Where(s => s.StadiumId == stadiumId).ToListAsync(ct);
        var total = await db.Seats.CountAsync(s => db.Sectors.Any(c => c.Id == s.SectorId && c.StadiumId == stadiumId), ct);
        var ev = new SaleEvent
        {
            MatchId = matchId, StadiumId = stadiumId, Competition = competition, Opponent = opponent, KickoffAt = kickoffAt,
            ShelterCapacity = shelter ?? total, ClosesAt = kickoffAt,
        };
        db.SaleEvents.Add(ev);
        var cat = new PriceCategory { SaleEventId = ev.Id, Name = "Standard", Price = await db.GetIntAsync(SettingKeys.DefaultPrice, ct) };
        db.PriceCategories.Add(cat);
        foreach (var s in sectors)
        {
            db.SaleSectors.Add(new SaleSector { SaleEventId = ev.Id, SectorId = s.Id, IsOpen = !s.IsAwayFans });
            db.SeatPrices.Add(new SeatPrice { SaleEventId = ev.Id, SectorId = s.Id, PriceCategoryId = cat.Id });
        }
        var caps = await db.Seats.Where(s => sectors.Select(x => x.Id).Contains(s.SectorId)).GroupBy(s => s.SectorId).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        ev.SaleLimit = SaleLimits.Calculate(caps.Where(c => sectors.First(s => s.Id == c.Key) is { IsAwayFans: false }).Select(c => c.N), ev.ShelterCapacity);
        return ev;
    }
}

/// <summary>Зайнятість місць події: продані (БД) та утримані (Redis) місця.</summary>
public static class SeatInventory
{
    /// <summary>Кількість недоступних місць за секторами.</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="holds">Сховище утримань.</param>
    /// <param name="saleEventId">Подія продажу.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task<Dictionary<Guid, int>> UnavailableCountBySectorAsync(TicketingDb db, Sales.ISeatHoldStore holds, Guid saleEventId, CancellationToken ct)
    {
        var live = Sales.Ticket.Occupying;
        var sold = await (from t in db.Tickets.AsNoTracking() where t.SaleEventId == saleEventId && live.Contains(t.Status)
                          join s in db.Seats on t.SeatId equals s.Id group s by s.SectorId into g select new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var sectors = await db.SaleSectors.AsNoTracking().Where(x => x.SaleEventId == saleEventId).Select(x => x.SectorId).ToListAsync(ct);
        var held = await holds.HeldCountsAsync(saleEventId, sectors);
        return sectors.ToDictionary(s => s, s => sold.GetValueOrDefault(s) + held.GetValueOrDefault(s));
    }

    /// <summary>Стани місць сектора (відсутній ключ — вільне): <c>Sold</c> або <c>Held</c>.</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="holds">Сховище утримань.</param>
    /// <param name="saleEventId">Подія продажу.</param>
    /// <param name="sectorId">Сектор.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task<Dictionary<Guid, string>> StatusesAsync(TicketingDb db, Sales.ISeatHoldStore holds, Guid saleEventId, Guid sectorId, CancellationToken ct)
    {
        var live = Sales.Ticket.Occupying;
        var result = (await holds.HeldSeatsAsync(saleEventId, sectorId)).ToDictionary(x => x, _ => "Held");
        var sold = await (from t in db.Tickets.AsNoTracking() where t.SaleEventId == saleEventId && live.Contains(t.Status)
                          join s in db.Seats on t.SeatId equals s.Id where s.SectorId == sectorId select t.SeatId).ToListAsync(ct);
        foreach (var id in sold) result[id] = "Sold";
        return result;
    }
}
