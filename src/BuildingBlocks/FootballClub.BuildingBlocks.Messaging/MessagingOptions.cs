namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Параметри підключення до RabbitMQ та топології обміну.</summary>
public sealed class MessagingOptions
{
    /// <summary>Назва topic-обміну, через який проходять усі інтеграційні події.</summary>
    public const string Exchange = "fc.events";

    /// <summary>Назва обміну для повідомлень, які не вдалося обробити (dead-letter).</summary>
    public const string DeadLetterExchange = "fc.events.dlx";

    /// <summary>URI підключення до RabbitMQ (<c>amqp://user:pass@host:5672</c>).</summary>
    public string Uri { get; init; } = "amqp://guest:guest@localhost:5672";
}
