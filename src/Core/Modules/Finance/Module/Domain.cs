namespace FootballClub.Core.Modules.Finance;

/// <summary>Вид бухгалтерського рядка експорту.</summary>
public enum EntryType
{
    /// <summary>Надходження за продані квитки.</summary>
    TicketSale,
    /// <summary>Повернення коштів за квитки.</summary>
    TicketRefund,
    /// <summary>Надходження за абонемент.</summary>
    SeasonTicket,
    /// <summary>Місячне нарахування за контрактом.</summary>
    ContractAccrual,
}

/// <summary>Надходження або повернення, створене з події Ticketing (<c>finance.revenue_entries</c>).</summary>
public sealed class RevenueEntry
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Ідентифікатор події-джерела (унікальний: ідемпотентність при повторній доставці).</summary>
    public Guid SourceEventId { get; set; }
    /// <summary>Вид (<see cref="EntryType.TicketSale"/>, <see cref="EntryType.TicketRefund"/>, <see cref="EntryType.SeasonTicket"/>).</summary>
    public EntryType Type { get; set; }
    /// <summary>Замовлення або абонемент (посилання для бухгалтерії; персональних даних немає).</summary>
    public Guid Reference { get; set; }
    /// <summary>Матч, якщо відомий.</summary>
    public Guid? MatchId { get; set; }
    /// <summary>Сума, UAH (завжди додатна; напрям задає <see cref="Type"/>).</summary>
    public decimal Amount { get; set; }
    /// <summary>Дата проведення (UTC, за часом події).</summary>
    public DateOnly PostedOn { get; set; }
    /// <summary>Пакет експорту, до якого рядок уже потрапив; <c>null</c> — ще не експортовано.</summary>
    public Guid? ExportBatchId { get; set; }
}

/// <summary>Місячне нарахування за контрактом (<c>finance.accruals</c>); унікальне за (контракт, місяць).</summary>
public sealed class Accrual
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Контракт.</summary>
    public Guid ContractId { get; set; }
    /// <summary>Сторона контракту: <c>Player</c> або <c>Staff</c>.</summary>
    public string PartyType { get; set; } = "";
    /// <summary>Гравець або працівник.</summary>
    public Guid PartyId { get; set; }
    /// <summary>Перший день місяця нарахування.</summary>
    public DateOnly Period { get; set; }
    /// <summary>Сума.</summary>
    public decimal Amount { get; set; }
    /// <summary>Валюта (ISO 4217).</summary>
    public string Currency { get; set; } = "EUR";
    /// <summary>Коли нараховано.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Пакет експорту.</summary>
    public Guid? ExportBatchId { get; set; }
}

/// <summary>Пакет експорту для бухгалтерської програми (<c>finance.export_batches</c>).</summary>
public sealed class ExportBatch
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    /// <summary>Період у форматі <c>yyyy-MM</c>.</summary>
    public string Period { get; set; } = "";
    /// <summary>Хто створив пакет.</summary>
    public Guid? CreatedBy { get; set; }
    /// <summary>Коли створено.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Кількість рядків у пакеті.</summary>
    public int RowCount { get; set; }
}
