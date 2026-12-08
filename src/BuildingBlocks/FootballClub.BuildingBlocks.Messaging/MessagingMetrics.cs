using System.Diagnostics.Metrics;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Метрики OpenTelemetry для outbox: <c>outbox_pending</c>, <c>outbox_failed</c>.</summary>
public static class MessagingMetrics
{
    private static long _pending;

    /// <summary>Назва метра для підключення до OpenTelemetry.</summary>
    public const string MeterName = "FootballClub.Messaging";

    private static readonly Meter Meter = new(MeterName);

    /// <summary>Лічильник повідомлень, що вичерпали ліміт спроб публікації.</summary>
    public static readonly Counter<long> OutboxFailed = Meter.CreateCounter<long>("outbox_failed");

    /// <summary>Спостережуваний датчик кількості неопублікованих повідомлень.</summary>
    public static readonly ObservableGauge<long> PendingGauge =
        Meter.CreateObservableGauge("outbox_pending", () => Interlocked.Read(ref _pending));

    /// <summary>Оновлює кількість неопублікованих повідомлень.</summary>
    /// <param name="value">Поточна кількість.</param>
    public static void SetPending(long value) => Interlocked.Exchange(ref _pending, value);
}
