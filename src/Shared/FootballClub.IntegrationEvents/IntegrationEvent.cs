namespace FootballClub.IntegrationEvents;

/// <summary>Базовий контракт інтеграційної події. Містить лише дані, без логіки.</summary>
/// <param name="EventId">Унікальний ідентифікатор події (використовується inbox для ідемпотентності).</param>
/// <param name="OccurredAt">Момент настання події (UTC).</param>
/// <param name="CorrelationId">Ідентифікатор кореляції для наскрізного трасування.</param>
/// <param name="Version">Версія контракту; зміни — лише додаванням необов'язкових полів.</param>
public abstract record IntegrationEvent(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, int Version = 1)
{
    /// <summary>Тип події, він же routing key в обміні <c>fc.events</c> (напр. <c>core.match.postponed</c>).</summary>
    public abstract string Type { get; }
}

/// <summary>Тестова подія для перевірки наскрізного ланцюга Core → RabbitMQ → Analytics (етап M0).</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="Message">Текст тестового повідомлення.</param>
public sealed record TestPing(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, string Message)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.test.ping";
}

/// <summary>Матч заплановано.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="Competition">Змагання.</param>
/// <param name="Opponent">Суперник.</param>
/// <param name="KickoffAt">Час початку.</param>
/// <param name="Venue">Місце (Home, Away, Neutral).</param>
public sealed record MatchScheduled(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, string Competition, string Opponent, DateTimeOffset KickoffAt, string Venue)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.match.scheduled";
}

/// <summary>Час матчу змінено.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="OldKickoffAt">Попередній час початку.</param>
/// <param name="NewKickoffAt">Новий час початку.</param>
public sealed record MatchRescheduled(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, DateTimeOffset OldKickoffAt, DateTimeOffset NewKickoffAt)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.match.rescheduled";
}

/// <summary>Матч перенесено; нова дата може бути ще невідомою.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="Reason">Причина.</param>
/// <param name="NewKickoffAt">Нова дата (якщо відома).</param>
public sealed record MatchPostponed(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, string Reason, DateTimeOffset? NewKickoffAt)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.match.postponed";
}

/// <summary>Матч призупинено.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="Reason">Причина.</param>
public sealed record MatchSuspended(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, string Reason)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.match.suspended";
}

/// <summary>Матч відновлено після призупинення.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="Reason">Причина (необов'язково).</param>
public sealed record MatchResumed(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, string? Reason)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.match.resumed";
}

/// <summary>Матч скасовано.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="Reason">Причина.</param>
public sealed record MatchCancelled(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, string Reason)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.match.cancelled";
}

/// <summary>Матч зіграно.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="Result">Результат.</param>
public sealed record MatchPlayed(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, string Result)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.match.played";
}

/// <summary>Гравця зареєстровано (активовано) в команді.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="PlayerId">Гравець.</param>
/// <param name="TeamId">Команда.</param>
public sealed record PlayerRegistered(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid PlayerId, Guid TeamId)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.player.registered";
}

/// <summary>Гравця архівовано.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="PlayerId">Гравець.</param>
public sealed record PlayerArchived(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid PlayerId)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.player.archived";
}

/// <summary>Статус допуску гравця змінився. Діагноз та інші медичні подробиці не передаються.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="PlayerId">Гравець.</param>
/// <param name="TeamId">Команда гравця.</param>
/// <param name="Status">Новий статус: <c>Cleared</c>, <c>LimitedClearance</c>, <c>IndividualTraining</c>, <c>NotCleared</c>.</param>
/// <param name="ExpectedReturnDate">Очікувана дата повернення.</param>
public sealed record ClearanceChanged(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid PlayerId, Guid TeamId,
    string Status, DateOnly? ExpectedReturnDate) : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.clearance.changed";
}

/// <summary>Квиток у складі події продажу: ідентифікатор, сектор і ціна (без даних вболівальника).</summary>
/// <param name="TicketId">Квиток.</param>
/// <param name="SectorCode">Код сектора.</param>
/// <param name="Price">Ціна, UAH.</param>
public sealed record TicketLine(Guid TicketId, string SectorCode, decimal Price);

/// <summary>Квитки продано (оплачене замовлення).</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="OrderId">Замовлення.</param>
/// <param name="TicketIds">Квитки.</param>
/// <param name="SaleEventId">Подія продажу.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="SectorCodes">Коди секторів проданих місць.</param>
/// <param name="Amount">Сума, UAH.</param>
/// <param name="Lines">Рядки за квитками (сектор і ціна) для аналітики за секторами; <c>null</c> у подіях, створених до M6.</param>
public sealed record TicketSold(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid OrderId, IReadOnlyList<Guid> TicketIds,
    Guid SaleEventId, Guid MatchId, IReadOnlyList<string> SectorCodes, decimal Amount, IReadOnlyList<TicketLine>? Lines = null) : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "ticketing.ticket.sold";
}

/// <summary>Кошти за квитки повернено.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="OrderId">Замовлення.</param>
/// <param name="TicketIds">Квитки.</param>
/// <param name="Amount">Сума повернення, UAH.</param>
public sealed record TicketRefunded(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid OrderId, IReadOnlyList<Guid> TicketIds, decimal Amount)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "ticketing.ticket.refunded";
}

/// <summary>Квиток відскановано на вході. Дані вболівальника не передаються.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="MatchId">Матч.</param>
/// <param name="SectorCode">Код сектора.</param>
/// <param name="ScannedAt">Час сканування.</param>
public sealed record EntryScanned(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid MatchId, string SectorCode, DateTimeOffset ScannedAt)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "ticketing.entry.scanned";
}

/// <summary>Абонемент продано.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="SeasonTicketId">Абонемент.</param>
/// <param name="ProductId">Продукт абонемента.</param>
/// <param name="Amount">Сума, UAH.</param>
public sealed record SeasonTicketSold(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid SeasonTicketId, Guid ProductId, decimal Amount)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "ticketing.seasonticket.sold";
}

/// <summary>Запит на сповіщення: обробляє Ticketing.Notifier.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="Channel">Канал: <c>email</c> або <c>sms</c>.</param>
/// <param name="TemplateKey">Ключ шаблону, напр. <c>ticket.purchased</c>.</param>
/// <param name="Recipients">Адреси (пошта чи телефон).</param>
/// <param name="Data">Дані для підстановки в шаблон.</param>
public sealed record NotificationRequested(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, string Channel, string TemplateKey,
    IReadOnlyList<string> Recipients, IReadOnlyDictionary<string, string> Data) : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "ticketing.notification.requested";
}

/// <summary>Членство вболівальника змінилося (вступ, вихід, новий рівень). Персональних даних не містить: <c>FanId</c> — непрозорий ідентифікатор.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="FanId">Вболівальник (непрозорий ідентифікатор).</param>
/// <param name="Tier">Рівень (<c>Member</c>, <c>Silver</c>, <c>Gold</c>); <c>null</c>, якщо вийшов.</param>
/// <param name="IsActive">Чи членство чинне.</param>
public sealed record MembershipChanged(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid FanId, string? Tier, bool IsActive)
    : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "ticketing.membership.changed";
}

/// <summary>Нараховано місячну витрату за контрактом. Містить ідентифікатори й суму; імен немає.</summary>
/// <param name="EventId">Ідентифікатор події.</param>
/// <param name="OccurredAt">Момент настання.</param>
/// <param name="CorrelationId">Ідентифікатор кореляції.</param>
/// <param name="ContractId">Контракт.</param>
/// <param name="PartyType">Сторона: <c>Player</c> або <c>Staff</c>.</param>
/// <param name="PartyId">Гравець або працівник.</param>
/// <param name="Period">Перший день місяця нарахування.</param>
/// <param name="Amount">Сума.</param>
/// <param name="Currency">Валюта (ISO 4217).</param>
public sealed record ContractAccrued(Guid EventId, DateTimeOffset OccurredAt, Guid CorrelationId, Guid ContractId, string PartyType, Guid PartyId,
    DateOnly Period, decimal Amount, string Currency) : IntegrationEvent(EventId, OccurredAt, CorrelationId)
{
    /// <inheritdoc />
    public override string Type => "core.contract.accrued";
}

