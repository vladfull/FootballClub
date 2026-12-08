using FootballClub.BuildingBlocks.Messaging;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Analytics;

/// <summary>Матч (довідкова проєкція з <c>core.match.*</c>; назви суперників не є персональними даними).</summary>
public sealed class MatchRow
{
    /// <summary>Матч.</summary>
    public Guid MatchId { get; set; }
    /// <summary>Змагання.</summary>
    public string Competition { get; set; } = "";
    /// <summary>Суперник.</summary>
    public string Opponent { get; set; } = "";
    /// <summary>Початок.</summary>
    public DateTimeOffset KickoffAt { get; set; }
    /// <summary>Місце: Home/Away/Neutral.</summary>
    public string Venue { get; set; } = "";
    /// <summary>Стан: Scheduled, Postponed, Cancelled, Played.</summary>
    public string Status { get; set; } = "Scheduled";
}

/// <summary>Поточний стан гравця (лише ідентифікатори й статус допуску; діагнозів немає).</summary>
public sealed class PlayerState
{
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Команда.</summary>
    public Guid TeamId { get; set; }
    /// <summary>Статус допуску: Cleared, LimitedClearance, IndividualTraining, NotCleared.</summary>
    public string Status { get; set; } = "Cleared";
    /// <summary>Чи гравець активний (не в архіві).</summary>
    public bool Active { get; set; } = true;
}

/// <summary>Історія змін допуску (ключ — id події, тож повторне опрацювання безпечне); основа для днів травм.</summary>
public sealed class ClearanceHistory
{
    /// <summary>Подія-джерело.</summary>
    public Guid EventId { get; set; }
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Новий статус.</summary>
    public string Status { get; set; } = "";
    /// <summary>Момент події.</summary>
    public DateTimeOffset At { get; set; }
}

/// <summary>Готовність складу на день (<c>squad_readiness_daily</c>).</summary>
public sealed class SquadReadinessDaily
{
    /// <summary>Дата (UTC).</summary>
    public DateOnly Date { get; set; }
    /// <summary>Команда.</summary>
    public Guid TeamId { get; set; }
    /// <summary>Гравців без обмежень.</summary>
    public int Cleared { get; set; }
    /// <summary>З обмеженим допуском.</summary>
    public int Limited { get; set; }
    /// <summary>На індивідуальних тренуваннях.</summary>
    public int Individual { get; set; }
    /// <summary>Недоступні.</summary>
    public int NotCleared { get; set; }
}

/// <summary>Дні недоступності гравця за сезон (<c>injury_days_by_player_season</c>).</summary>
public sealed class InjuryDays
{
    /// <summary>Гравець.</summary>
    public Guid PlayerId { get; set; }
    /// <summary>Сезон (<c>2026/27</c>; сезон починається 1 липня).</summary>
    public string Season { get; set; } = "";
    /// <summary>Закриті періоди <c>NotCleared</c>, діб.</summary>
    public int Days { get; set; }
}

/// <summary>Нарахування за контрактом (<c>core.contract.accrued</c>); без ідентифікаторів сторін.</summary>
public sealed class ContractAccrualRow
{
    /// <summary>Контракт.</summary>
    public Guid ContractId { get; set; }
    /// <summary>Перший день місяця.</summary>
    public DateOnly Period { get; set; }
    /// <summary>Player або Staff.</summary>
    public string PartyType { get; set; } = "";
    /// <summary>Сума.</summary>
    public decimal Amount { get; set; }
    /// <summary>Валюта.</summary>
    public string Currency { get; set; } = "";
}

/// <summary>Витрати на контракти за місяць (<c>contract_costs_monthly</c>).</summary>
public sealed class ContractCostsMonthly
{
    /// <summary>Перший день місяця.</summary>
    public DateOnly Period { get; set; }
    /// <summary>Player або Staff.</summary>
    public string PartyType { get; set; } = "";
    /// <summary>Валюта.</summary>
    public string Currency { get; set; } = "";
    /// <summary>Сума.</summary>
    public decimal Amount { get; set; }
    /// <summary>Кількість контрактів.</summary>
    public int Contracts { get; set; }
}

/// <summary>Проданий квиток (без даних вболівальника).</summary>
public sealed class SoldTicket
{
    /// <summary>Квиток.</summary>
    public Guid TicketId { get; set; }
    /// <summary>Матч.</summary>
    public Guid MatchId { get; set; }
    /// <summary>Сектор.</summary>
    public string SectorCode { get; set; } = "";
    /// <summary>Ціна, UAH.</summary>
    public decimal Price { get; set; }
    /// <summary>Чи повернено кошти.</summary>
    public bool Refunded { get; set; }
}

/// <summary>Продаж за матчем і сектором (<c>ticket_sales_by_match_sector</c>).</summary>
public sealed class TicketSalesByMatchSector
{
    /// <summary>Матч.</summary>
    public Guid MatchId { get; set; }
    /// <summary>Сектор.</summary>
    public string SectorCode { get; set; } = "";
    /// <summary>Чинних проданих квитків.</summary>
    public int Tickets { get; set; }
    /// <summary>Надходження, UAH.</summary>
    public decimal Revenue { get; set; }
}

/// <summary>Скан на вході (ключ — id події).</summary>
public sealed class EntryScanRow
{
    /// <summary>Подія-джерело.</summary>
    public Guid EventId { get; set; }
    /// <summary>Матч.</summary>
    public Guid MatchId { get; set; }
    /// <summary>Сектор.</summary>
    public string SectorCode { get; set; } = "";
}

/// <summary>Відвідуваність за матчем і сектором (<c>attendance_by_match</c>).</summary>
public sealed class AttendanceByMatch
{
    /// <summary>Матч.</summary>
    public Guid MatchId { get; set; }
    /// <summary>Сектор.</summary>
    public string SectorCode { get; set; } = "";
    /// <summary>Кількість проходів.</summary>
    public int Scanned { get; set; }
}

/// <summary>Членство (непрозорий ідентифікатор і рівень; ім'я/пошта в Analytics не потрапляють) — <c>membership_stats</c>.</summary>
public sealed class MembershipRow
{
    /// <summary>Непрозорий ідентифікатор вболівальника.</summary>
    public Guid FanId { get; set; }
    /// <summary>Рівень: Member, Silver, Gold.</summary>
    public string Tier { get; set; } = "Member";
    /// <summary>Чи членство чинне.</summary>
    public bool Active { get; set; }
}

/// <summary>Тестовий запис про отриману подію <c>core.test.ping</c> (перевірка ланцюга M0).</summary>
public sealed class ReceivedPing
{
    /// <summary>Ідентифікатор події.</summary>
    public Guid EventId { get; set; }
    /// <summary>Текст повідомлення.</summary>
    public string Message { get; set; } = "";
    /// <summary>Момент отримання (UTC).</summary>
    public DateTimeOffset ReceivedAt { get; set; }
}

/// <summary>Контекст бази <c>analytics</c>: inbox і проєкції подій. Analytics не читає чужих БД: усе будується з подій RabbitMQ.</summary>
/// <param name="options">Параметри контексту.</param>
public sealed class AnalyticsDb(DbContextOptions<AnalyticsDb> options) : DbContext(options)
{
    /// <summary>Таблиця <c>received_pings</c>.</summary>
    public DbSet<ReceivedPing> ReceivedPings => Set<ReceivedPing>();
    /// <summary>Матчі.</summary>
    public DbSet<MatchRow> Matches => Set<MatchRow>();
    /// <summary>Стан гравців.</summary>
    public DbSet<PlayerState> Players => Set<PlayerState>();
    /// <summary>Історія допуску.</summary>
    public DbSet<ClearanceHistory> ClearanceHistory => Set<ClearanceHistory>();
    /// <summary>Готовність складу по днях.</summary>
    public DbSet<SquadReadinessDaily> SquadReadiness => Set<SquadReadinessDaily>();
    /// <summary>Дні травм.</summary>
    public DbSet<InjuryDays> Injuries => Set<InjuryDays>();
    /// <summary>Нарахування за контрактами.</summary>
    public DbSet<ContractAccrualRow> Accruals => Set<ContractAccrualRow>();
    /// <summary>Витрати на контракти по місяцях.</summary>
    public DbSet<ContractCostsMonthly> ContractCosts => Set<ContractCostsMonthly>();
    /// <summary>Продані квитки.</summary>
    public DbSet<SoldTicket> SoldTickets => Set<SoldTicket>();
    /// <summary>Продаж за секторами.</summary>
    public DbSet<TicketSalesByMatchSector> TicketSales => Set<TicketSalesByMatchSector>();
    /// <summary>Скани на вході.</summary>
    public DbSet<EntryScanRow> EntryScans => Set<EntryScanRow>();
    /// <summary>Відвідуваність.</summary>
    public DbSet<AttendanceByMatch> Attendance => Set<AttendanceByMatch>();
    /// <summary>Членства.</summary>
    public DbSet<MembershipRow> Memberships => Set<MembershipRow>();

    /// <inheritdoc />
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.ApplyMessaging("messaging", inbox: true);
        b.Entity<ReceivedPing>(e => { e.ToTable("received_pings"); e.HasKey(x => x.EventId); e.Property(x => x.EventId).ValueGeneratedNever(); });
        b.Entity<MatchRow>(e => { e.ToTable("matches"); e.HasKey(x => x.MatchId); e.Property(x => x.MatchId).ValueGeneratedNever(); e.HasIndex(x => x.KickoffAt); });
        b.Entity<PlayerState>(e => { e.ToTable("player_state"); e.HasKey(x => x.PlayerId); e.Property(x => x.PlayerId).ValueGeneratedNever(); e.HasIndex(x => x.TeamId); });
        b.Entity<ClearanceHistory>(e => { e.ToTable("clearance_history"); e.HasKey(x => x.EventId); e.Property(x => x.EventId).ValueGeneratedNever(); e.HasIndex(x => new { x.PlayerId, x.At }); });
        b.Entity<SquadReadinessDaily>(e => { e.ToTable("squad_readiness_daily"); e.HasKey(x => new { x.Date, x.TeamId }); });
        b.Entity<InjuryDays>(e => { e.ToTable("injury_days_by_player_season"); e.HasKey(x => new { x.PlayerId, x.Season }); });
        b.Entity<ContractAccrualRow>(e => { e.ToTable("contract_accruals"); e.HasKey(x => new { x.ContractId, x.Period }); e.Property(x => x.Amount).HasPrecision(14, 2); });
        b.Entity<ContractCostsMonthly>(e => { e.ToTable("contract_costs_monthly"); e.HasKey(x => new { x.Period, x.PartyType, x.Currency }); e.Property(x => x.Amount).HasPrecision(14, 2); });
        b.Entity<SoldTicket>(e => { e.ToTable("sold_tickets"); e.HasKey(x => x.TicketId); e.Property(x => x.TicketId).ValueGeneratedNever(); e.Property(x => x.Price).HasPrecision(14, 2); e.HasIndex(x => x.MatchId); });
        b.Entity<TicketSalesByMatchSector>(e => { e.ToTable("ticket_sales_by_match_sector"); e.HasKey(x => new { x.MatchId, x.SectorCode }); e.Property(x => x.Revenue).HasPrecision(14, 2); });
        b.Entity<EntryScanRow>(e => { e.ToTable("entry_scans"); e.HasKey(x => x.EventId); e.Property(x => x.EventId).ValueGeneratedNever(); e.HasIndex(x => x.MatchId); });
        b.Entity<AttendanceByMatch>(e => { e.ToTable("attendance_by_match"); e.HasKey(x => new { x.MatchId, x.SectorCode }); });
        b.Entity<MembershipRow>(e => { e.ToTable("membership_stats"); e.HasKey(x => x.FanId); e.Property(x => x.FanId).ValueGeneratedNever(); });
    }
}

/// <summary>Маркер збірки Analytics для архітектурних тестів.</summary>
public sealed class AssemblyMarker;
