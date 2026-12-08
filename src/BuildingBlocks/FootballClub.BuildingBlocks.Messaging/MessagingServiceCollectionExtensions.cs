using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FootballClub.BuildingBlocks.Messaging;

/// <summary>Підключення механізмів обміну подіями до DI.</summary>
public static class MessagingServiceCollectionExtensions
{
    /// <summary>Реєструє параметри RabbitMQ (<c>RabbitMq:Uri</c>) і видавця подій.</summary>
    /// <param name="s">Колекція сервісів.</param>
    /// <param name="cfg">Конфігурація.</param>
    public static IServiceCollection AddMessaging(this IServiceCollection s, IConfiguration cfg)
    {
        s.AddSingleton(new MessagingOptions { Uri = cfg["RabbitMq:Uri"] ?? new MessagingOptions().Uri });
        s.AddSingleton<IEventPublisher, RabbitMqPublisher>();
        return s;
    }

    /// <summary>Додає фоновий <see cref="OutboxDispatcher{TDbContext}"/> для контексту.</summary>
    /// <typeparam name="TDbContext">Контекст з таблицею outbox.</typeparam>
    /// <param name="s">Колекція сервісів.</param>
    public static IServiceCollection AddOutboxDispatcher<TDbContext>(this IServiceCollection s) where TDbContext : DbContext =>
        s.AddHostedService<OutboxDispatcher<TDbContext>>();

    /// <summary>Додає споживача подій з чергою та обробниками.</summary>
    /// <typeparam name="TDbContext">Контекст з таблицею inbox.</typeparam>
    /// <param name="s">Колекція сервісів.</param>
    /// <param name="consumerName">Назва споживача.</param>
    /// <param name="queue">Назва черги.</param>
    /// <param name="configure">Реєстрація обробників; їхні типи додаються в DI як scoped.</param>
    public static IServiceCollection AddEventConsumer<TDbContext>(
        this IServiceCollection s, string consumerName, string queue, Action<EventHandlerRegistry> configure)
        where TDbContext : DbContext
    {
        var registry = new EventHandlerRegistry();
        configure(registry);
        foreach (var r in registry.Items) s.AddScoped(r.HandlerType);
        s.AddSingleton(new EventConsumerOptions(consumerName, queue));
        s.AddSingleton(registry);
        return s.AddHostedService<RabbitMqConsumer<TDbContext>>();
    }
}
