using System.Diagnostics.Metrics;

namespace FootballClub.Ticketing.Sales;

/// <summary>Метрики продажу квитків; <c>Meter "FootballClub.Ticketing"</c>.</summary>
public static class TicketingMetrics
{
    /// <summary>Назва <see cref="Meter"/>.</summary>
    public const string MeterName = "FootballClub.Ticketing";

    private static readonly Meter Meter = new(MeterName);

    /// <summary>Створені замовлення.</summary>
    public static readonly Counter<long> OrdersCreated = Meter.CreateCounter<long>("orders_created_total");

    /// <summary>Конфлікти при утриманні місць (місце вже утримане).</summary>
    public static readonly Counter<long> SeatHoldConflicts = Meter.CreateCounter<long>("seat_hold_conflicts_total");

    /// <summary>Результати платежів за тегом <c>result</c> (<c>success</c>, <c>failed</c>, <c>error</c>) для алерту «помилки оплати &gt; 5 %».</summary>
    public static readonly Counter<long> Payments = Meter.CreateCounter<long>("payments_total");

    /// <summary>Фіксує результат платежу.</summary>
    /// <param name="result">Значення тегу <c>result</c>.</param>
    public static void Payment(string result) => Payments.Add(1, new KeyValuePair<string, object?>("result", result));

    private static long _queueLength;

    /// <summary>Остання відома довжина черги (оновлюється при вході та опитуванні).</summary>
    public static readonly ObservableGauge<long> QueueLength = Meter.CreateObservableGauge("queue_length", () => Interlocked.Read(ref _queueLength));

    /// <summary>Запам'ятовує довжину черги для метрики.</summary>
    /// <param name="length">Довжина.</param>
    public static void ObserveQueue(long length) => Interlocked.Exchange(ref _queueLength, length);
}
