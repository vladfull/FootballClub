using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing;

/// <summary>Налаштування Ticketing у таблиці <c>settings</c> (ключ → значення); змінюються без перезапуску.</summary>
public sealed class Setting
{
    /// <summary>Ключ налаштування.</summary>
    public string Key { get; set; } = "";
    /// <summary>Значення (рядок).</summary>
    public string Value { get; set; } = "";
}

/// <summary>Імена налаштувань і значення за замовчуванням.</summary>
public static class SettingKeys
{
    /// <summary>Тривалість утримання місця, хвилини (10).</summary>
    public const string HoldMinutes = "hold_minutes";
    /// <summary>Максимум місць в одному замовленні (6).</summary>
    public const string MaxSeatsPerOrder = "max_seats_per_order";
    /// <summary>Скільки хвилин замовлення очікує оплату.</summary>
    public const string OrderPaymentMinutes = "order_payment_minutes";
    /// <summary>Ціна за замовчуванням для автоматично створеної категорії, UAH.</summary>
    public const string DefaultPrice = "default_price";
    /// <summary>Скільки членів у черзі допускається одночасно до вибору місць.</summary>
    public const string QueueAdmitBatch = "queue_admit_batch";
    /// <summary>Тривалість допуску з черги, хвилини.</summary>
    public const string AdmissionMinutes = "admission_minutes";
    /// <summary>На скільки раніше члени клубу отримують доступ до продажу, години (1).</summary>
    public const string MemberPriorityHours = "member_priority_hours";

    /// <summary>Значення за замовчуванням.</summary>
    public static readonly IReadOnlyDictionary<string, string> Defaults = new Dictionary<string, string>
    {
        [HoldMinutes] = "10", [MaxSeatsPerOrder] = "6", [OrderPaymentMinutes] = "15", [DefaultPrice] = "300",
        [QueueAdmitBatch] = "200", [AdmissionMinutes] = "15", [MemberPriorityHours] = "1",
    };
}

/// <summary>Читання налаштувань із БД зі значеннями за замовчуванням.</summary>
public static class SettingsExtensions
{
    /// <summary>Повертає ціле налаштування.</summary>
    /// <param name="db">Контекст.</param>
    /// <param name="key">Ключ.</param>
    /// <param name="ct">Токен скасування.</param>
    public static async Task<int> GetIntAsync(this TicketingDb db, string key, CancellationToken ct = default)
    {
        var v = await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return int.TryParse(v, out var n) ? n : int.Parse(SettingKeys.Defaults[key]);
    }
}
