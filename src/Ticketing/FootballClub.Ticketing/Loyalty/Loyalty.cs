using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.Sales;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing.Loyalty;

/// <summary>Вид запису журналу балів (<c>loyalty_ledger</c>).</summary>
public enum LoyaltyKind
{
    /// <summary>Бали за покупку (1 бал за кожні N грн).</summary>
    Purchase,
    /// <summary>Бали за відвідування матчу (скан на вході).</summary>
    Attendance,
    /// <summary>Списання балів вболівальником.</summary>
    Redemption,
    /// <summary>Ручне коригування менеджером.</summary>
    Adjustment,
}

/// <summary>Членство вболівальника в клубі.</summary>
public sealed class Membership
{
    /// <summary>Вболівальник (ключ).</summary>
    public Guid FanId { get; set; }
    /// <summary>Чи членство чинне.</summary>
    public bool IsActive { get; set; } = true;
    /// <summary>Коли вступив.</summary>
    public DateTimeOffset JoinedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Коли вийшов (якщо вийшов).</summary>
    public DateTimeOffset? LeftAt { get; set; }
}

/// <summary>Запис журналу балів; ледже лише додається (баланс = сума <see cref="Points"/>).</summary>
public sealed class LoyaltyEntry
{
    /// <summary>Ідентифікатор.</summary>
    public long Id { get; set; }
    /// <summary>Вболівальник.</summary>
    public Guid FanId { get; set; }
    /// <summary>Вид.</summary>
    public LoyaltyKind Kind { get; set; }
    /// <summary>Зміна балів (від'ємна для списання).</summary>
    public int Points { get; set; }
    /// <summary>Об'єкт-причина (замовлення або квиток) для ідемпотентності; <c>null</c> для ручних записів.</summary>
    public Guid? RefId { get; set; }
    /// <summary>Коментар.</summary>
    public string? Note { get; set; }
    /// <summary>Час запису.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Правила лояльності; чисті функції для unit-тестів.</summary>
public static class LoyaltyRules
{
    /// <summary>Назви рівнів за зростанням.</summary>
    public static readonly string[] Tiers = ["Member", "Silver", "Gold"];

    /// <summary>Бали за покупку: <c>⌊сума / uahPerPoint⌋</c> (за замовчуванням 1 бал за 10 грн).</summary>
    /// <param name="amount">Сума, UAH.</param>
    /// <param name="uahPerPoint">Скільки гривень на один бал (&gt; 0).</param>
    public static int PurchasePoints(decimal amount, int uahPerPoint) => uahPerPoint <= 0 || amount <= 0 ? 0 : (int)Math.Floor(amount / uahPerPoint);

    /// <summary>Рівень за сумарно зароблених балів (списання рівень не знижує).</summary>
    /// <param name="lifetimeEarned">Зароблено за весь час.</param>
    /// <param name="silverFrom">Поріг Silver.</param>
    /// <param name="goldFrom">Поріг Gold.</param>
    public static string TierFor(int lifetimeEarned, int silverFrom, int goldFrom) =>
        lifetimeEarned >= goldFrom ? "Gold" : lifetimeEarned >= silverFrom ? "Silver" : "Member";
}

/// <summary>Ключі налаштувань лояльності (значення за замовчуванням — у <see cref="Defaults"/>).</summary>
public static class LoyaltySettings
{
    /// <summary>Бали за відвідування матчу (10).</summary>
    public const string PointsPerMatch = "loyalty_points_per_match";
    /// <summary>Гривень на один бал за покупку (10).</summary>
    public const string UahPerPoint = "loyalty_uah_per_point";
    /// <summary>Поріг рівня Silver (зароблених балів).</summary>
    public const string SilverFrom = "loyalty_tier_silver";
    /// <summary>Поріг рівня Gold.</summary>
    public const string GoldFrom = "loyalty_tier_gold";

    /// <summary>Значення за замовчуванням, що додаються до <see cref="SettingKeys.Defaults"/>.</summary>
    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        [PointsPerMatch] = "10", [UahPerPoint] = "10", [SilverFrom] = "200", [GoldFrom] = "1000",
    };

    /// <summary>Читає ціле налаштування лояльності.</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="key">Ключ.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task<int> GetAsync(TicketingDb db, string key, CancellationToken ct)
    {
        var v = await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return int.TryParse(v, out var n) ? n : int.Parse(Defaults[key]);
    }
}

/// <summary>Стан членства у відповіді API.</summary>
/// <param name="IsMember">Чи є чинне членство.</param>
/// <param name="Tier">Рівень (<c>null</c>, якщо не член).</param>
/// <param name="Balance">Поточний баланс балів.</param>
/// <param name="LifetimeEarned">Зароблено за весь час.</param>
/// <param name="NextTier">Наступний рівень.</param>
/// <param name="PointsToNext">Балів до наступного рівня.</param>
/// <param name="JoinedAt">Дата вступу.</param>
/// <param name="PriorityHours">На скільки годин раніше членам відкривається продаж.</param>
public sealed record MembershipDto(bool IsMember, string? Tier, int Balance, int LifetimeEarned, string? NextTier, int? PointsToNext, DateTimeOffset? JoinedAt, int PriorityHours);

/// <summary>Запис історії балів у відповіді API.</summary>
/// <param name="Id">Ідентифікатор.</param>
/// <param name="Kind">Вид.</param>
/// <param name="Points">Зміна балів.</param>
/// <param name="Note">Коментар.</param>
/// <param name="CreatedAt">Час.</param>
public sealed record LoyaltyEntryDto(long Id, LoyaltyKind Kind, int Points, string? Note, DateTimeOffset CreatedAt);

/// <summary>Тіло списання балів.</summary>
/// <param name="Points">Скільки балів списати (&gt; 0).</param>
/// <param name="Note">Призначення.</param>
public sealed record RedeemRequest(int Points, string? Note);

/// <summary>Тіло коригування балів менеджером.</summary>
/// <param name="Points">Зміна (може бути від'ємною, не нуль).</param>
/// <param name="Note">Обов'язкова причина.</param>
public sealed record AdjustRequest(int Points, string? Note);

/// <summary>Нові значення правил лояльності (порожні поля не змінюються).</summary>
/// <param name="PointsPerMatch">Бали за матч.</param>
/// <param name="UahPerPoint">Гривень на бал.</param>
/// <param name="SilverFrom">Поріг Silver.</param>
/// <param name="GoldFrom">Поріг Gold.</param>
/// <param name="MemberPriorityHours">Пріоритет членів, години.</param>
public sealed record LoyaltyRulesDto(int? PointsPerMatch, int? UahPerPoint, int? SilverFrom, int? GoldFrom, int? MemberPriorityHours);

/// <summary>Членство й бали: реалізує пріоритет у черзі, нарахування за покупки та відвідування.</summary>
/// <param name="db">Контекст Ticketing.</param>
public sealed class LoyaltyService(TicketingDb db) : IMembershipLookup, ILoyaltyHook, IAttendanceHook
{
    /// <inheritdoc />
    public Task<bool> IsMemberAsync(Guid fanId, CancellationToken ct = default) =>
        db.Memberships.AsNoTracking().AnyAsync(m => m.FanId == fanId && m.IsActive, ct);

    /// <inheritdoc />
    public async Task OnOrderPaidAsync(Guid fanId, Guid orderId, decimal amount, CancellationToken ct = default)
    {
        var pts = LoyaltyRules.PurchasePoints(amount, await LoyaltySettings.GetAsync(db, LoyaltySettings.UahPerPoint, ct));
        await AccrueAsync(fanId, LoyaltyKind.Purchase, pts, orderId, "purchase", ct);
    }

    /// <inheritdoc />
    public async Task OnEntryAsync(Guid fanId, Guid ticketId, CancellationToken ct = default) =>
        await AccrueAsync(fanId, LoyaltyKind.Attendance, await LoyaltySettings.GetAsync(db, LoyaltySettings.PointsPerMatch, ct), ticketId, "attendance", ct);

    /// <summary>Нараховує бали чинному члену клубу; повторний виклик для того самого об'єкта нічого не змінює.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="kind">Вид.</param>
    /// <param name="points">Бали.</param>
    /// <param name="refId">Замовлення або квиток.</param>
    /// <param name="note">Коментар.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task AccrueAsync(Guid fanId, LoyaltyKind kind, int points, Guid refId, string note, CancellationToken ct)
    {
        if (points <= 0 || !await IsMemberAsync(fanId, ct)) return;
        if (await db.LoyaltyLedger.AnyAsync(l => l.Kind == kind && l.RefId == refId, ct)) return;
        var before = await StateAsync(fanId, ct);
        db.LoyaltyLedger.Add(new LoyaltyEntry { FanId = fanId, Kind = kind, Points = points, RefId = refId, Note = note });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { db.ChangeTracker.Clear(); return; }
        await PublishIfTierChangedAsync(fanId, before.Tier, ct);
    }

    /// <summary>Рахує стан членства вболівальника.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<MembershipDto> StateAsync(Guid fanId, CancellationToken ct)
    {
        var m = await db.Memberships.AsNoTracking().FirstOrDefaultAsync(x => x.FanId == fanId, ct);
        var hours = await db.GetIntAsync(SettingKeys.MemberPriorityHours, ct);
        var rows = await db.LoyaltyLedger.AsNoTracking().Where(l => l.FanId == fanId).Select(l => l.Points).ToListAsync(ct);
        var balance = rows.Sum(); var earned = rows.Where(p => p > 0).Sum();
        if (m is not { IsActive: true }) return new MembershipDto(false, null, balance, earned, null, null, m?.JoinedAt, hours);
        var silver = await LoyaltySettings.GetAsync(db, LoyaltySettings.SilverFrom, ct);
        var gold = await LoyaltySettings.GetAsync(db, LoyaltySettings.GoldFrom, ct);
        var tier = LoyaltyRules.TierFor(earned, silver, gold);
        var (next, need) = tier switch { "Member" => ("Silver", silver - earned), "Silver" => ("Gold", gold - earned), _ => ((string?)null, 0) };
        return new MembershipDto(true, tier, balance, earned, next, next is null ? null : need, m.JoinedAt, hours);
    }

    /// <summary>Вступ у клуб (ідемпотентно).</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<MembershipDto> JoinAsync(Guid fanId, CancellationToken ct)
    {
        var m = await db.Memberships.FirstOrDefaultAsync(x => x.FanId == fanId, ct);
        if (m is { IsActive: true }) return await StateAsync(fanId, ct);
        if (m is null) db.Memberships.Add(new Membership { FanId = fanId }); else { m.IsActive = true; m.LeftAt = null; m.JoinedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync(ct);
        var state = await StateAsync(fanId, ct);
        await PublishAsync(fanId, state.Tier, true, ct);
        return state;
    }

    /// <summary>Вихід із клубу; історія балів зберігається.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task LeaveAsync(Guid fanId, CancellationToken ct)
    {
        var m = await db.Memberships.FirstOrDefaultAsync(x => x.FanId == fanId && x.IsActive, ct);
        if (m is null) return;
        m.IsActive = false; m.LeftAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        await PublishAsync(fanId, null, false, ct);
    }

    /// <summary>Списує або коригує бали (баланс не може стати від'ємним).</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="kind">Redemption або Adjustment.</param>
    /// <param name="points">Зміна балів.</param>
    /// <param name="note">Коментар.</param>
    /// <param name="ct">Токен скасування.</param>
    public async Task<Result<MembershipDto>> ChangeAsync(Guid fanId, LoyaltyKind kind, int points, string? note, CancellationToken ct)
    {
        if (points == 0) return Result<MembershipDto>.Failure(Error.Validation("ticketing.loyalty.zero_points", "Кількість балів не може бути нульовою"));
        var before = await StateAsync(fanId, ct);
        if (before.Balance + points < 0) return Result<MembershipDto>.Failure(Error.Unprocessable("ticketing.loyalty.insufficient_points", "Недостатньо балів"));
        db.LoyaltyLedger.Add(new LoyaltyEntry { FanId = fanId, Kind = kind, Points = points, Note = note?.Trim() });
        await db.SaveChangesAsync(ct);
        await PublishIfTierChangedAsync(fanId, before.Tier, ct);
        return Result<MembershipDto>.Success(await StateAsync(fanId, ct));
    }

    private async Task PublishIfTierChangedAsync(Guid fanId, string? oldTier, CancellationToken ct)
    {
        var now = await StateAsync(fanId, ct);
        if (now.IsMember && now.Tier != oldTier) await PublishAsync(fanId, now.Tier, true, ct);
    }

    private async Task PublishAsync(Guid fanId, string? tier, bool active, CancellationToken ct)
    {
        db.AddOutboxEvent(new MembershipChanged(Guid.CreateVersion7(), DateTimeOffset.UtcNow, Guid.NewGuid(), fanId, tier, active));
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Ендпоїнти членства й балів.</summary>
public static class LoyaltyEndpoints
{
    /// <summary>Мапить <c>/me/membership</c>, <c>/me/loyalty</c> (Fan) та адміністрування правил (TicketManager).</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapLoyaltyEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/v1/ticketing");
        var fan = g.MapGroup("").RequireAuthorization(Policies.FanOnly);

        fan.MapGet("me/membership", async (HttpContext http, TicketingDb db, LoyaltyService svc, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            return Results.Ok(await svc.StateAsync(f.Id, ct));
        });
        fan.MapPost("me/membership", async (HttpContext http, TicketingDb db, LoyaltyService svc, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            return Results.Ok(await svc.JoinAsync(f.Id, ct));
        });
        fan.MapDelete("me/membership", async (HttpContext http, TicketingDb db, LoyaltyService svc, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            await svc.LeaveAsync(f.Id, ct);
            return Results.NoContent();
        });
        fan.MapGet("me/loyalty", async (HttpContext http, TicketingDb db, LoyaltyService svc, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            var items = await db.LoyaltyLedger.AsNoTracking().Where(l => l.FanId == f.Id).OrderByDescending(l => l.Id).Take(200)
                .Select(l => new LoyaltyEntryDto(l.Id, l.Kind, l.Points, l.Note, l.CreatedAt)).ToListAsync(ct);
            return Results.Ok(new { state = await svc.StateAsync(f.Id, ct), items });
        });
        fan.MapPost("me/loyalty/redeem", async (RedeemRequest r, HttpContext http, TicketingDb db, LoyaltyService svc, CancellationToken ct) =>
        {
            var f = await FanDirectory.EnsureAsync(db, http.User, ct);
            if (r.Points <= 0) return ApiResults.Problem(Error.Validation("ticketing.loyalty.invalid_points", "Вкажіть додатну кількість балів"));
            if (!await svc.IsMemberAsync(f.Id, ct)) return ApiResults.Problem(Error.Unprocessable("ticketing.loyalty.not_member", "Спочатку вступіть до клубу"));
            return (await svc.ChangeAsync(f.Id, LoyaltyKind.Redemption, -r.Points, r.Note, ct)).ToHttp();
        });

        var admin = g.MapGroup("").RequireAuthorization(Policies.TicketingAdmin);
        admin.MapGet("loyalty/rules", async (TicketingDb db, CancellationToken ct) => Results.Ok(new LoyaltyRulesDto(
            await LoyaltySettings.GetAsync(db, LoyaltySettings.PointsPerMatch, ct), await LoyaltySettings.GetAsync(db, LoyaltySettings.UahPerPoint, ct),
            await LoyaltySettings.GetAsync(db, LoyaltySettings.SilverFrom, ct), await LoyaltySettings.GetAsync(db, LoyaltySettings.GoldFrom, ct),
            await db.GetIntAsync(SettingKeys.MemberPriorityHours, ct))));
        admin.MapPut("loyalty/rules", async (LoyaltyRulesDto r, TicketingDb db, CancellationToken ct) =>
        {
            if (new[] { r.PointsPerMatch, r.SilverFrom, r.GoldFrom, r.MemberPriorityHours }.Any(v => v < 0) || r.UahPerPoint <= 0)
                return ApiResults.Problem(Error.Validation("ticketing.loyalty.invalid_rules", "Значення мають бути невід'ємними, гривень на бал — додатне"));
            if (r.SilverFrom is not null && r.GoldFrom is not null && r.SilverFrom > r.GoldFrom)
                return ApiResults.Problem(Error.Validation("ticketing.loyalty.invalid_tiers", "Поріг Silver не може перевищувати поріг Gold"));
            async Task Set(string key, int? v)
            {
                if (v is null) return;
                var s = await db.Settings.FirstOrDefaultAsync(x => x.Key == key, ct);
                if (s is null) db.Settings.Add(new Setting { Key = key, Value = v.Value.ToString() }); else s.Value = v.Value.ToString();
            }
            await Set(LoyaltySettings.PointsPerMatch, r.PointsPerMatch); await Set(LoyaltySettings.UahPerPoint, r.UahPerPoint);
            await Set(LoyaltySettings.SilverFrom, r.SilverFrom); await Set(LoyaltySettings.GoldFrom, r.GoldFrom);
            await Set(SettingKeys.MemberPriorityHours, r.MemberPriorityHours);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });
        admin.MapPost("fans/{id:guid}/loyalty/adjust", async (Guid id, AdjustRequest r, TicketingDb db, LoyaltyService svc, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(r.Note)) return ApiResults.Problem(Error.Validation("ticketing.loyalty.note_required", "Вкажіть причину коригування"));
            if (!await db.Fans.AnyAsync(f => f.Id == id, ct)) return ApiResults.Problem(Error.NotFound("ticketing.fan.not_found", "Вболівальника не знайдено"));
            return (await svc.ChangeAsync(id, LoyaltyKind.Adjustment, r.Points, r.Note, ct)).ToHttp();
        });
    }
}
