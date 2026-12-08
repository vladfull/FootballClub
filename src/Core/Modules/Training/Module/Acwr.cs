using System.Globalization;
using FootballClub.Core.Modules.Medical.Contracts;
using FootballClub.Core.Modules.Team.Contracts;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;

namespace FootballClub.Core.Modules.Training;

/// <summary>Пороги ACWR (бізнес-параметри не в коді).</summary>
/// <param name="High">Верхній поріг: ACWR &gt; High → <see cref="LoadFlagKind.High"/>.</param>
/// <param name="Low">Нижній поріг: ACWR &lt; Low → <see cref="LoadFlagKind.Low"/>.</param>
public sealed record AcwrThresholds(decimal High, decimal Low)
{
    /// <summary>Значення за замовчуванням: 1.5 і 0.8.</summary>
    public static readonly AcwrThresholds Default = new(1.5m, 0.8m);
}

/// <summary>Результат розрахунку ACWR на дату.</summary>
/// <param name="Acute">Гостре навантаження: сума <c>session_load</c> за 7 днів.</param>
/// <param name="Chronic">Хронічне: середнє тижневе навантаження за 28 днів (сума за 28 днів / 4).</param>
/// <param name="Acwr">Acute / Chronic; <c>null</c>, якщо розрахунок неможливий.</param>
/// <param name="Flag">Прапорець.</param>
public sealed record AcwrResult(decimal Acute, decimal Chronic, decimal? Acwr, LoadFlagKind Flag);

/// <summary>Розрахунок ACWR: чиста функція без доступу до БД, для модульних тестів.</summary>
/// <remarks>
/// Гостре = сума навантаження за 7 днів (D−6…D); хронічне = сума за 28 днів (D−27…D) / 4.
/// Якщо в гравця менше 28 днів історії (перший запис пізніше за D−27) або хронічне = 0 — ACWR не обчислюється
/// (<c>Acwr = null</c>), прапорець <see cref="LoadFlagKind.Normal"/>. Див. <c>docs/assumptions.md</c>.
/// </remarks>
public static class AcwrCalculator
{
    /// <summary>Довжина вікна гострого навантаження, днів.</summary>
    public const int AcuteDays = 7;

    /// <summary>Довжина вікна хронічного навантаження, днів.</summary>
    public const int ChronicDays = 28;

    /// <summary>Обчислює ACWR гравця на дату.</summary>
    /// <param name="daily">Навантаження за днями (сума <c>session_load</c>).</param>
    /// <param name="firstDate">Дата першого запису навантаження гравця.</param>
    /// <param name="date">Дата розрахунку.</param>
    /// <param name="t">Пороги.</param>
    public static AcwrResult Compute(IReadOnlyDictionary<DateOnly, decimal> daily, DateOnly firstDate, DateOnly date, AcwrThresholds t)
    {
        decimal Sum(int days) { decimal s = 0; for (var i = 0; i < days; i++) s += daily.GetValueOrDefault(date.AddDays(-i)); return s; }
        var acute = Sum(AcuteDays);
        var chronic = Sum(ChronicDays) / (ChronicDays / AcuteDays);
        if (date.DayNumber - firstDate.DayNumber < ChronicDays - 1 || chronic == 0) return new AcwrResult(acute, chronic, null, LoadFlagKind.Normal);
        var acwr = Math.Round(acute / chronic, 3);
        return new AcwrResult(acute, chronic, acwr, acwr > t.High ? LoadFlagKind.High : acwr < t.Low ? LoadFlagKind.Low : LoadFlagKind.Normal);
    }
}

/// <summary>Налаштування й перерахунок прапорців ACWR.</summary>
internal static class LoadFlags
{
    /// <summary>Ключ налаштування верхнього порогу.</summary>
    public const string HighKey = "acwr.high_threshold";
    /// <summary>Ключ налаштування нижнього порогу.</summary>
    public const string LowKey = "acwr.low_threshold";

    /// <summary>Читає пороги з таблиці налаштувань (відсутні значення — за замовчуванням).</summary>
    public static async Task<AcwrThresholds> ThresholdsAsync(TrainingDbContext db, CancellationToken ct)
    {
        var rows = await db.Settings.AsNoTracking().Where(s => s.Key == HighKey || s.Key == LowKey).ToListAsync(ct);
        decimal Get(string key, decimal def) => rows.FirstOrDefault(r => r.Key == key) is { } r
            && decimal.TryParse(r.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : def;
        return new AcwrThresholds(Get(HighKey, AcwrThresholds.Default.High), Get(LowKey, AcwrThresholds.Default.Low));
    }

    /// <summary>
    /// Перераховує прапорці лише для постраждалих гравців і дат: для кожного гравця — від першої зміненої дати до
    /// мінімуму з (остання змінена дата + 27 днів) і <paramref name="today"/>, бо рядок впливає на вікно 28 днів уперед.
    /// </summary>
    public static async Task RecalculateAsync(TrainingDbContext db, IReadOnlyCollection<(Guid PlayerId, DateOnly Date)> affected, DateOnly today, CancellationToken ct)
    {
        if (affected.Count == 0) return;
        var t = await ThresholdsAsync(db, ct);
        foreach (var g in affected.GroupBy(a => a.PlayerId))
        {
            var from = g.Min(a => a.Date); var to = g.Max(a => a.Date).AddDays(AcwrCalculator.ChronicDays - 1); if (to > today) to = today;
            if (to < from) continue;
            var windowStart = from.AddDays(-(AcwrCalculator.ChronicDays - 1));
            var rows = await db.LoadMetrics.AsNoTracking().Where(m => m.PlayerId == g.Key && m.Date >= windowStart && m.Date <= to).Select(m => new { m.Date, m.SessionLoad }).ToListAsync(ct);
            var daily = rows.GroupBy(r => r.Date).ToDictionary(x => x.Key, x => x.Sum(r => r.SessionLoad));
            var first = await db.LoadMetrics.Where(m => m.PlayerId == g.Key).MinAsync(m => (DateOnly?)m.Date, ct);
            if (first is null) continue;
            var existing = await db.LoadFlags.Where(f => f.PlayerId == g.Key && f.Date >= from && f.Date <= to).ToDictionaryAsync(f => f.Date, ct);
            for (var d = from < first.Value ? first.Value : from; d <= to; d = d.AddDays(1))
            {
                var r = AcwrCalculator.Compute(daily, first.Value, d, t);
                if (!existing.TryGetValue(d, out var f)) { f = new LoadFlag { PlayerId = g.Key, Date = d }; db.LoadFlags.Add(f); }
                f.AcuteLoad = r.Acute; f.ChronicLoad = r.Chronic; f.Acwr = r.Acwr; f.Flag = r.Flag;
            }
        }
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Пороги ACWR у API.</summary>
/// <param name="HighThreshold">Верхній поріг.</param>
/// <param name="LowThreshold">Нижній поріг.</param>
public sealed record AcwrSettingsDto(decimal HighThreshold, decimal LowThreshold);

/// <summary>Рядок таблиці навантаження й готовності команди.</summary>
/// <param name="PlayerId">Гравець.</param>
/// <param name="PlayerName">Прізвище та ім'я.</param>
/// <param name="Clearance">Статус допуску (без причин і діагнозу).</param>
/// <param name="AcuteLoad">Гостре навантаження (7 днів).</param>
/// <param name="ChronicLoad">Хронічне навантаження.</param>
/// <param name="Acwr">ACWR (<c>null</c> — недостатньо даних).</param>
/// <param name="Flag">Прапорець.</param>
/// <param name="Minutes7d">Хвилини за 7 днів.</param>
public sealed record LoadFlagRowDto(Guid PlayerId, string PlayerName, ClearanceState Clearance, decimal AcuteLoad, decimal ChronicLoad, decimal? Acwr, LoadFlagKind Flag, int Minutes7d);

/// <summary>Прапорці навантаження команди на дату.</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="Date">Дата розрахунку (<c>null</c>, якщо даних немає).</param>
/// <param name="HighThreshold">Верхній поріг.</param>
/// <param name="LowThreshold">Нижній поріг.</param>
/// <param name="Items">Гравці.</param>
public sealed record TeamLoadFlagsDto(Guid TeamId, DateOnly? Date, decimal HighThreshold, decimal LowThreshold, IReadOnlyList<LoadFlagRowDto> Items);

/// <summary>Агрегат прапорців команди без імен (для керівництва).</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="Date">Дата.</param>
/// <param name="High">Кількість гравців з High.</param>
/// <param name="Low">Кількість гравців з Low.</param>
/// <param name="Normal">Кількість гравців у нормі.</param>
public sealed record LoadFlagsSummaryDto(Guid TeamId, DateOnly? Date, int High, int Low, int Normal);

/// <summary>Навантаження команди за день.</summary>
/// <param name="Date">Дата.</param>
/// <param name="SessionLoad">Сума навантаження.</param>
/// <param name="Minutes">Сума хвилин.</param>
/// <param name="Players">Кількість гравців із даними.</param>
public sealed record TeamDailyLoadDto(DateOnly Date, decimal SessionLoad, int Minutes, int Players);

/// <summary>Навантаження команди за період.</summary>
/// <param name="TeamId">Команда.</param>
/// <param name="From">Початок.</param>
/// <param name="To">Кінець.</param>
/// <param name="Daily">Підсумки за днями.</param>
public sealed record TeamLoadDto(Guid TeamId, DateOnly From, DateOnly To, IReadOnlyList<TeamDailyLoadDto> Daily);

/// <summary>Ендпоїнти прапорців ACWR та налаштувань.</summary>
public static class LoadFlagEndpoints
{
    private static IResult OutOfScope() => ApiResults.Problem(Error.Forbidden("training.team_out_of_scope", "Команда не належить до ваших команд"));

    /// <summary>Підключає <c>/api/v1/teams/{id}/load-flags</c>, <c>/load</c> та <c>/api/v1/training/settings</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static IEndpointRouteBuilder MapLoadFlagEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/teams/{id:guid}/load-flags", async (Guid id, DateOnly? date, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, IClearanceLookup cl, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, id)) return OutOfScope();
            var players = await dir.ListByTeamAsync(id, ct);
            var ids = players.Select(p => p.Id).ToList();
            var t = await LoadFlags.ThresholdsAsync(db, ct);
            var d = date ?? await db.LoadMetrics.Where(m => ids.Contains(m.PlayerId)).MaxAsync(m => (DateOnly?)m.Date, ct);
            if (d is null) return Results.Ok(new TeamLoadFlagsDto(id, null, t.High, t.Low, []));
            var flags = await db.LoadFlags.AsNoTracking().Where(f => f.Date == d && ids.Contains(f.PlayerId)).ToDictionaryAsync(f => f.PlayerId, ct);
            var from = d.Value.AddDays(-(AcwrCalculator.AcuteDays - 1));
            var minutes = (await db.LoadMetrics.AsNoTracking().Where(m => ids.Contains(m.PlayerId) && m.Date >= from && m.Date <= d).Select(m => new { m.PlayerId, m.DurationMin }).ToListAsync(ct))
                .GroupBy(m => m.PlayerId).ToDictionary(g => g.Key, g => g.Sum(x => x.DurationMin));
            var info = await cl.GetInfoAsync(ids, ct);
            var items = players.Select(p =>
            {
                flags.TryGetValue(p.Id, out var f);
                return new LoadFlagRowDto(p.Id, p.FullName, info.TryGetValue(p.Id, out var c) ? c.Status : ClearanceState.Cleared,
                    f?.AcuteLoad ?? 0, f?.ChronicLoad ?? 0, f?.Acwr, f?.Flag ?? LoadFlagKind.Normal, minutes.GetValueOrDefault(p.Id));
            }).OrderBy(x => x.PlayerName).ToList();
            return Results.Ok(new TeamLoadFlagsDto(id, d, t.High, t.Low, items));
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Read));

        app.MapGet("/api/v1/teams/{id:guid}/load-flags/summary", async (Guid id, DateOnly? date, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, id)) return OutOfScope();
            var ids = (await dir.ListByTeamAsync(id, ct)).Select(p => p.Id).ToList();
            var d = date ?? await db.LoadMetrics.Where(m => ids.Contains(m.PlayerId)).MaxAsync(m => (DateOnly?)m.Date, ct);
            if (d is null) return Results.Ok(new LoadFlagsSummaryDto(id, null, 0, 0, ids.Count));
            var counts = await db.LoadFlags.AsNoTracking().Where(f => f.Date == d && ids.Contains(f.PlayerId)).GroupBy(f => f.Flag).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
            int N(LoadFlagKind k) => counts.FirstOrDefault(c => c.Key == k)?.N ?? 0;
            return Results.Ok(new LoadFlagsSummaryDto(id, d, N(LoadFlagKind.High), N(LoadFlagKind.Low), ids.Count - N(LoadFlagKind.High) - N(LoadFlagKind.Low)));
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Aggregate));

        app.MapGet("/api/v1/teams/{id:guid}/load", async (Guid id, DateOnly from, DateOnly to, ClaimsPrincipal u, TrainingDbContext db, IPlayerDirectory dir, CancellationToken ct) =>
        {
            if (!TrainingAccess.CanAccess(u, id)) return OutOfScope();
            if (to < from || to.DayNumber - from.DayNumber > 366) return ApiResults.Problem(Error.Validation("training.load.period_invalid", "Період: від 1 до 366 днів, from ≤ to"));
            var ids = (await dir.ListByTeamAsync(id, ct)).Select(p => p.Id).ToList();
            var rows = await db.LoadMetrics.AsNoTracking().Where(m => ids.Contains(m.PlayerId) && m.Date >= from && m.Date <= to).Select(m => new { m.Date, m.PlayerId, m.SessionLoad, m.DurationMin }).ToListAsync(ct);
            var daily = rows.GroupBy(r => r.Date).OrderBy(g => g.Key)
                .Select(g => new TeamDailyLoadDto(g.Key, g.Sum(x => x.SessionLoad), g.Sum(x => x.DurationMin), g.Select(x => x.PlayerId).Distinct().Count())).ToList();
            return Results.Ok(new TeamLoadDto(id, from, to, daily));
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Read));

        app.MapGet("/api/v1/training/settings", async (TrainingDbContext db, CancellationToken ct) =>
        {
            var t = await LoadFlags.ThresholdsAsync(db, ct);
            return Results.Ok(new AcwrSettingsDto(t.High, t.Low));
        }).RequireAuthorization(p => p.RequireRole(TrainingAccess.Aggregate));

        app.MapPut("/api/v1/training/settings", async (AcwrSettingsDto r, TrainingDbContext db, CancellationToken ct) =>
        {
            if (r.LowThreshold <= 0 || r.HighThreshold <= r.LowThreshold || r.HighThreshold > 5)
                return ApiResults.Problem(Error.Validation("training.settings.thresholds_invalid", "Потрібно 0 < нижній поріг < верхній поріг ≤ 5"));
            foreach (var (key, value) in new[] { (LoadFlags.HighKey, r.HighThreshold), (LoadFlags.LowKey, r.LowThreshold) })
            {
                var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, ct);
                var text = value.ToString(CultureInfo.InvariantCulture);
                if (row is null) db.Settings.Add(new TrainingSetting { Key = key, Value = text }); else row.Value = text;
            }
            await db.SaveChangesAsync(ct);
            await db.LoadFlags.Where(f => f.Acwr != null && f.Acwr > r.HighThreshold).ExecuteUpdateAsync(s => s.SetProperty(f => f.Flag, LoadFlagKind.High), ct);
            await db.LoadFlags.Where(f => f.Acwr != null && f.Acwr < r.LowThreshold).ExecuteUpdateAsync(s => s.SetProperty(f => f.Flag, LoadFlagKind.Low), ct);
            await db.LoadFlags.Where(f => f.Acwr != null && f.Acwr >= r.LowThreshold && f.Acwr <= r.HighThreshold).ExecuteUpdateAsync(s => s.SetProperty(f => f.Flag, LoadFlagKind.Normal), ct);
            return Results.Ok(r);
        }).RequireAuthorization(Policies.AdminOnly);

        return app;
    }
}
