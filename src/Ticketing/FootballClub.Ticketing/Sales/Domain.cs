namespace FootballClub.Ticketing.Sales;

/// <summary>Вболівальник (ідентифікатор збігається з <c>sub</c> облікового запису в Identity).</summary>
public sealed class Fan
{
    /// <summary>Ідентифікатор користувача Identity.</summary>
    public Guid Id { get; set; }
    /// <summary>Електронна пошта (з токена); використовується для листів.</summary>
    public string? Email { get; set; }
    /// <summary>Ім'я для відображення.</summary>
    public string? DisplayName { get; set; }
    /// <summary>Телефон для SMS-сповіщень (необов'язково).</summary>
    public string? Phone { get; set; }
    /// <summary>Мова листів: <c>uk</c> або <c>en</c>.</summary>
    public string Language { get; set; } = "uk";
    /// <summary>Згода на маркетингові повідомлення.</summary>
    public bool MarketingConsent { get; set; }
    /// <summary>Коли востаннє змінено згоду.</summary>
    public DateTimeOffset? ConsentChangedAt { get; set; }
    /// <summary>Створено.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

/// <summary>Статус замовлення.</summary>
public enum OrderStatus
{
    /// <summary>Очікує оплати.</summary>
    PendingPayment,
    /// <summary>Оплачено.</summary>
    Paid,
    /// <summary>Строк оплати минув.</summary>
    Expired,
    /// <summary>Скасовано.</summary>
    Cancelled,
    /// <summary>Повністю повернено.</summary>
    Refunded,
    /// <summary>Частково повернено.</summary>
    PartiallyRefunded
}

/// <summary>Замовлення квитків.</summary>
public sealed class Order
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Вболівальник.</summary>
    public Guid FanId { get; set; }
    /// <summary>Подія продажу (<c>null</c> для замовлення абонемента).</summary>
    public Guid? SaleEventId { get; set; }
    /// <summary>Продукт абонемента (<c>null</c> для замовлення квитків на матч).</summary>
    public Guid? SeasonTicketProductId { get; set; }
    /// <summary>Статус.</summary>
    public OrderStatus Status { get; set; } = OrderStatus.PendingPayment;
    /// <summary>Ключ ідемпотентності (<c>Idempotency-Key</c>); унікальний.</summary>
    public string IdempotencyKey { get; set; } = "";
    /// <summary>Утримання, з якого створено замовлення (одне утримання — одне замовлення).</summary>
    public Guid? HoldId { get; set; }
    /// <summary>Сума, UAH.</summary>
    public decimal TotalAmount { get; set; }
    /// <summary>Валюта.</summary>
    public string Currency { get; set; } = "UAH";
    /// <summary>Ідентифікатор платежу в провайдері.</summary>
    public string? PaymentRef { get; set; }
    /// <summary>Посилання на оплату.</summary>
    public string? PaymentUrl { get; set; }
    /// <summary>Постачальник платежу.</summary>
    public string Provider { get; set; } = "fake";
    /// <summary>До якого моменту очікується оплата.</summary>
    public DateTimeOffset ExpiresAt { get; set; }
    /// <summary>Створено.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Оплачено.</summary>
    public DateTimeOffset? PaidAt { get; set; }
    /// <summary>Рядки замовлення.</summary>
    public List<OrderItem> Items { get; set; } = [];
}

/// <summary>Рядок замовлення — місце з ціною на момент замовлення.</summary>
public sealed class OrderItem
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Замовлення.</summary>
    public Guid OrderId { get; set; }
    /// <summary>Місце.</summary>
    public Guid SeatId { get; set; }
    /// <summary>Ціна, UAH.</summary>
    public decimal Price { get; set; }
}

/// <summary>Статус квитка.</summary>
public enum TicketStatus
{
    /// <summary>Чинний.</summary>
    Active,
    /// <summary>Використаний (відсканований на вході).</summary>
    Used,
    /// <summary>Очікує рішення вболівальника після перенесення матчу.</summary>
    PendingDecision,
    /// <summary>Обміняний на нову дату.</summary>
    Exchanged,
    /// <summary>Кошти повернено.</summary>
    Refunded,
    /// <summary>Скасований.</summary>
    Cancelled
}

/// <summary>Квиток.</summary>
public sealed class Ticket
{
    /// <summary>Статуси, за яких місце вважається зайнятим (часткове унікальне обмеження).</summary>
    public static readonly TicketStatus[] Occupying = [TicketStatus.Active, TicketStatus.Used, TicketStatus.PendingDecision];

    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Замовлення (<c>null</c> — квиток абонемента).</summary>
    public Guid? OrderId { get; set; }
    /// <summary>Подія продажу.</summary>
    public Guid SaleEventId { get; set; }
    /// <summary>Місце.</summary>
    public Guid SeatId { get; set; }
    /// <summary>Власник.</summary>
    public Guid FanId { get; set; }
    /// <summary>Абонемент, якщо квиток створено ним.</summary>
    public Guid? SeasonTicketId { get; set; }
    /// <summary>Ціна, UAH.</summary>
    public decimal Price { get; set; }
    /// <summary>Статус.</summary>
    public TicketStatus Status { get; set; } = TicketStatus.Active;
    /// <summary>Випадковий 128-бітний токен для QR; унікальний.</summary>
    public string QrToken { get; set; } = NewQrToken();
    /// <summary>Створено.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Час використання.</summary>
    public DateTimeOffset? UsedAt { get; set; }
    /// <summary>Строк, до якого вболівальник має вирішити долю квитка (після перенесення матчу).</summary>
    public DateTimeOffset? DecisionDeadline { get; set; }

    /// <summary>Генерує криптографічно випадковий 128-бітний токен (base64url).</summary>
    public static string NewQrToken() => Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16))
        .Replace('+', '-').Replace('/', '_').TrimEnd('=');
}

/// <summary>Повернення коштів за квитки одного замовлення.</summary>
public sealed class Refund
{
    /// <summary>Ідентифікатор.</summary>
    public Guid Id { get; set; } = Guid.NewGuid();
    /// <summary>Замовлення.</summary>
    public Guid OrderId { get; set; }
    /// <summary>Сума, UAH.</summary>
    public decimal Amount { get; set; }
    /// <summary>Причина: <c>Postponed</c>, <c>Cancelled</c>, <c>LatePayment</c>, <c>FanRequest</c>.</summary>
    public string Reason { get; set; } = "";
    /// <summary>Стан: <c>Pending</c>, <c>Processing</c>, <c>Done</c>, <c>Failed</c>.</summary>
    public string Status { get; set; } = "Pending";
    /// <summary>Ідентифікатор повернення в провайдері.</summary>
    public string? ProviderRef { get; set; }
    /// <summary>Кількість спроб.</summary>
    public int Attempts { get; set; }
    /// <summary>Остання помилка.</summary>
    public string? LastError { get; set; }
    /// <summary>Квитки, за які повертаються кошти (ідентифікатори через кому).</summary>
    public string TicketIds { get; set; } = "";
    /// <summary>Створено.</summary>
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Завершено.</summary>
    public DateTimeOffset? CompletedAt { get; set; }
    /// <summary>Коли взято в обробку (для відновлення завислих).</summary>
    public DateTimeOffset? ProcessingSince { get; set; }
}
