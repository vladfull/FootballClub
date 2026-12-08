using System.Diagnostics;
using System.Text;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Трасування RabbitMQ: передавання контексту W3C <c>traceparent</c> заголовками повідомлень.</summary>
public static class MessagingTracing
{
    /// <summary>Заголовок повідомлення з контекстом траси.</summary>
    public const string TraceParentHeader = "traceparent";

    /// <summary>Джерело трасування публікації та споживання.</summary>
    public static readonly ActivitySource Source = new(MessagingMetrics.MeterName);

    /// <summary>Формує заголовки повідомлення з контекстом поточної операції.</summary>
    /// <param name="activity">Операція публікації; якщо <c>null</c>, береться поточна.</param>
    /// <returns>Заголовки або <c>null</c>, якщо трасування не ведеться.</returns>
    public static Dictionary<string, object?>? Inject(Activity? activity)
    {
        var current = activity ?? Activity.Current;
        return current?.Id is { } id ? new Dictionary<string, object?> { [TraceParentHeader] = Encoding.ASCII.GetBytes(id) } : null;
    }

    /// <summary>Відновлює контекст траси з заголовків повідомлення.</summary>
    /// <param name="headers">Заголовки.</param>
    /// <returns>Контекст або порожній, якщо заголовка немає чи він пошкоджений.</returns>
    public static ActivityContext Extract(IDictionary<string, object?>? headers) =>
        headers is not null && headers.TryGetValue(TraceParentHeader, out var v) && v is byte[] bytes
        && ActivityContext.TryParse(Encoding.ASCII.GetString(bytes), null, isRemote: true, out var ctx) ? ctx : default;
}
