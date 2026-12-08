using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing.Venue;

/// <summary>Тіло створення/зміни стадіону.</summary>
/// <param name="Name">Назва.</param>
/// <param name="City">Місто.</param>
/// <param name="IsHome">Чи домашній стадіон (лише один).</param>
public sealed record StadiumRequest(string? Name, string? City, bool? IsHome = null);

/// <summary>Тіло створення/зміни сектору.</summary>
/// <param name="Code">Код.</param>
/// <param name="Name">Назва.</param>
/// <param name="IsAwayFans">Сектор гостей.</param>
public sealed record SectorRequest(string? Code, string? Name, bool? IsAwayFans);

/// <summary>Стадіон у відповіді.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Name">Назва.</param>
/// <param name="City">Місто.</param>
/// <param name="SeatCount">Кількість місць.</param>
/// <param name="IsHome">Чи домашній стадіон.</param>
public sealed record StadiumDto(Guid Id, string Name, string? City, int SeatCount, bool IsHome);

/// <summary>Сектор у відповіді.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Code">Код.</param>
/// <param name="Name">Назва.</param>
/// <param name="IsAwayFans">Сектор гостей.</param>
/// <param name="SeatCount">Кількість місць.</param>
public sealed record SectorDto(Guid Id, string Code, string Name, bool IsAwayFans, int SeatCount);

/// <summary>Помилка рядка CSV.</summary>
/// <param name="Line">Номер рядка (з 1).</param>
/// <param name="Message">Опис.</param>
public sealed record ImportError(int Line, string Message);

/// <summary>Результат імпорту місць.</summary>
/// <param name="Imported">Додано місць.</param>
/// <param name="Skipped">Пропущено (дублікати).</param>
/// <param name="Errors">Помилки рядків.</param>
public sealed record ImportResult(int Imported, int Skipped, IReadOnlyList<ImportError> Errors);

/// <summary>Ендпоїнти стадіонів, секторів і місць; доступні менеджеру квитків.</summary>
public static class VenueEndpoints
{
    /// <summary>Максимальний розмір CSV із місцями, байт.</summary>
    public const int MaxCsvBytes = 5 * 1024 * 1024;

    /// <summary>Мапить ендпоїнти під <c>/api/v1/ticketing</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapVenueEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/ticketing/stadiums").RequireAuthorization(Policies.TicketingAdmin);

        g.MapGet("", async (TicketingDb db, CancellationToken ct) =>
            Results.Ok(await db.Stadiums.AsNoTracking().OrderBy(s => s.Name)
                .Select(s => new StadiumDto(s.Id, s.Name, s.City, db.Seats.Count(x => db.Sectors.Any(c => c.Id == x.SectorId && c.StadiumId == s.Id)), s.IsHome)).ToListAsync(ct)));

        g.MapPost("", async (StadiumRequest r, TicketingDb db, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Name)) return ApiResults.Problem(Error.Validation("ticketing.stadium.name_required", "Потрібна назва стадіону"));
            var s = new Stadium { Name = r.Name.Trim(), City = r.City?.Trim(), IsHome = r.IsHome ?? false };
            if (s.IsHome) await db.Stadiums.Where(x => x.IsHome).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsHome, false), ct);
            db.Stadiums.Add(s); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/ticketing/stadiums/{s.Id}", new StadiumDto(s.Id, s.Name, s.City, 0, s.IsHome));
        });

        g.MapPatch("{id:guid}", async (Guid id, StadiumRequest r, TicketingDb db, CancellationToken ct) =>
        {
            var s = await db.Stadiums.FindAsync([id], ct);
            if (s is null) return StadiumNotFound();
            if (r.Name is not null) { if (string.IsNullOrWhiteSpace(r.Name)) return ApiResults.Problem(Error.Validation("ticketing.stadium.name_required", "Потрібна назва стадіону")); s.Name = r.Name.Trim(); }
            if (r.City is not null) s.City = r.City.Trim();
            if (r.IsHome is not null)
            {
                if (r.IsHome.Value) await db.Stadiums.Where(x => x.IsHome && x.Id != id).ExecuteUpdateAsync(u => u.SetProperty(x => x.IsHome, false), ct);
                s.IsHome = r.IsHome.Value;
            }
            await db.SaveChangesAsync(ct);
            return Results.Ok(new StadiumDto(s.Id, s.Name, s.City, await db.Seats.CountAsync(x => db.Sectors.Any(c => c.Id == x.SectorId && c.StadiumId == id), ct), s.IsHome));
        });

        g.MapDelete("{id:guid}", async (Guid id, TicketingDb db, CancellationToken ct) =>
        {
            var s = await db.Stadiums.FindAsync([id], ct);
            if (s is null) return StadiumNotFound();
            if (await db.SaleEvents.AnyAsync(e => e.StadiumId == id, ct) || await db.Sectors.AnyAsync(c => c.StadiumId == id, ct))
                return ApiResults.Problem(Error.Conflict("ticketing.stadium.in_use", "Стадіон має сектори або події продажу"));
            db.Stadiums.Remove(s); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapGet("{id:guid}/sectors", async (Guid id, TicketingDb db, CancellationToken ct) =>
            Results.Ok(await db.Sectors.AsNoTracking().Where(s => s.StadiumId == id).OrderBy(s => s.Code)
                .Select(s => new SectorDto(s.Id, s.Code, s.Name, s.IsAwayFans, db.Seats.Count(x => x.SectorId == s.Id))).ToListAsync(ct)));

        g.MapPost("{id:guid}/sectors", async (Guid id, SectorRequest r, TicketingDb db, CancellationToken ct) =>
        {
            if (!await db.Stadiums.AnyAsync(s => s.Id == id, ct)) return StadiumNotFound();
            var code = r.Code?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(code)) return ApiResults.Problem(Error.Validation("ticketing.sector.code_required", "Потрібен код сектора"));
            if (await db.Sectors.AnyAsync(s => s.StadiumId == id && s.Code == code, ct))
                return ApiResults.Problem(Error.Conflict("ticketing.sector.duplicate_code", "Сектор з таким кодом уже існує"));
            var c = new Sector { StadiumId = id, Code = code, Name = string.IsNullOrWhiteSpace(r.Name) ? $"Сектор {code}" : r.Name.Trim(), IsAwayFans = r.IsAwayFans ?? false };
            db.Sectors.Add(c); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/ticketing/stadiums/{id}/sectors/{c.Id}", new SectorDto(c.Id, c.Code, c.Name, c.IsAwayFans, 0));
        });

        g.MapPatch("{id:guid}/sectors/{sectorId:guid}", async (Guid id, Guid sectorId, SectorRequest r, TicketingDb db, CancellationToken ct) =>
        {
            var c = await db.Sectors.FirstOrDefaultAsync(s => s.Id == sectorId && s.StadiumId == id, ct);
            if (c is null) return SectorNotFound();
            if (r.Name is not null) c.Name = r.Name.Trim();
            if (r.IsAwayFans is not null) c.IsAwayFans = r.IsAwayFans.Value;
            await db.SaveChangesAsync(ct);
            return Results.Ok(new SectorDto(c.Id, c.Code, c.Name, c.IsAwayFans, await db.Seats.CountAsync(x => x.SectorId == c.Id, ct)));
        });

        g.MapDelete("{id:guid}/sectors/{sectorId:guid}", async (Guid id, Guid sectorId, TicketingDb db, CancellationToken ct) =>
        {
            var c = await db.Sectors.FirstOrDefaultAsync(s => s.Id == sectorId && s.StadiumId == id, ct);
            if (c is null) return SectorNotFound();
            if (await db.SaleSectors.AnyAsync(s => s.SectorId == sectorId, ct))
                return ApiResults.Problem(Error.Conflict("ticketing.sector.in_use", "Сектор використовується в подіях продажу"));
            await db.Seats.Where(s => s.SectorId == sectorId).ExecuteDeleteAsync(ct);
            db.Sectors.Remove(c); await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        g.MapPost("{id:guid}/seats/import", async (Guid id, HttpRequest req, TicketingDb db, CancellationToken ct) =>
        {
            if (!await db.Stadiums.AnyAsync(s => s.Id == id, ct)) return StadiumNotFound();
            string text;
            try
            {
                if (req.HasFormContentType)
                {
                    var f = (await req.ReadFormAsync(ct)).Files.FirstOrDefault();
                    if (f is null) return ApiResults.Problem(Error.Validation("ticketing.seats.file_required", "Потрібен CSV-файл"));
                    if (f.Length > MaxCsvBytes) return ApiResults.Problem(Error.Validation("ticketing.seats.file_too_large", "Файл завеликий"));
                    using var sr = new StreamReader(f.OpenReadStream()); text = await sr.ReadToEndAsync(ct);
                }
                else
                {
                    if (req.ContentLength > MaxCsvBytes) return ApiResults.Problem(Error.Validation("ticketing.seats.file_too_large", "Файл завеликий"));
                    using var sr = new StreamReader(req.Body); text = await sr.ReadToEndAsync(ct);
                }
            }
            catch (Exception e) when (e is InvalidDataException or BadHttpRequestException or IOException)
            {
                return ApiResults.Problem(Error.Validation("ticketing.seats.file_required", "Потрібен CSV-файл"));
            }
            return Results.Ok(await ImportAsync(db, id, text, ct));
        });
    }

    /// <summary>
    /// Імпортує місця з CSV <c>sector_code;row;number;is_accessible</c>; некоректні рядки повертаються у списку помилок,
    /// дублікати (сектор, ряд, місце) пропускаються.
    /// </summary>
    /// <param name="db">Контекст.</param>
    /// <param name="stadiumId">Стадіон.</param>
    /// <param name="csv">Вміст CSV.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task<ImportResult> ImportAsync(TicketingDb db, Guid stadiumId, string csv, CancellationToken ct)
    {
        var sectors = await db.Sectors.Where(s => s.StadiumId == stadiumId).ToDictionaryAsync(s => s.Code, s => s.Id, ct);
        var existing = (await db.Seats.Where(s => db.Sectors.Any(c => c.Id == s.SectorId && c.StadiumId == stadiumId))
            .Select(s => new { s.SectorId, s.Row, s.Number }).ToListAsync(ct)).Select(s => (s.SectorId, s.Row, s.Number)).ToHashSet();
        var errors = new List<ImportError>(); var add = new List<Seat>(); var skipped = 0; var line = 0;
        foreach (var raw in csv.Split('\n'))
        {
            line++;
            var l = raw.Trim().TrimStart('\uFEFF');
            if (l.Length == 0) continue;
            var p = l.Split(';');
            if (line == 1 && p[0].Equals("sector_code", StringComparison.OrdinalIgnoreCase)) continue;
            if (p.Length < 3 || p.Length > 4) { errors.Add(new(line, "Очікується sector_code;row;number;is_accessible")); continue; }
            if (!sectors.TryGetValue(p[0].Trim().ToUpperInvariant(), out var sid)) { errors.Add(new(line, $"Невідомий сектор '{p[0].Trim()}'")); continue; }
            if (!int.TryParse(p[1], out var row) || row < 1 || !int.TryParse(p[2], out var num) || num < 1) { errors.Add(new(line, "Ряд і місце мають бути додатними числами")); continue; }
            var acc = p.Length == 4 && p[3].Trim() is "1" or "true" or "True" or "TRUE" or "yes";
            if (!existing.Add((sid, row, num))) { skipped++; continue; }
            add.Add(new Seat { SectorId = sid, Row = row, Number = num, IsAccessible = acc });
        }
        foreach (var chunk in add.Chunk(5000)) { db.Seats.AddRange(chunk); await db.SaveChangesAsync(ct); db.ChangeTracker.Clear(); }
        return new ImportResult(add.Count, skipped, errors);
    }

    private static IResult StadiumNotFound() => ApiResults.Problem(Error.NotFound("ticketing.stadium.not_found", "Стадіон не знайдено"));
    private static IResult SectorNotFound() => ApiResults.Problem(Error.NotFound("ticketing.sector.not_found", "Сектор не знайдено"));
}
