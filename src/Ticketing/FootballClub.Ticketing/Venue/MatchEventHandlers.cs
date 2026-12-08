using FootballClub.BuildingBlocks.Messaging;
using FootballClub.IntegrationEvents;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FootballClub.Ticketing.Venue;

/// <summary>Обробка <c>core.match.scheduled</c>: для домашнього матчу створює подію продажу.</summary>
/// <param name="db">Контекст.</param>
/// <param name="cfg">Конфігурація.</param>
/// <param name="log">Журнал.</param>
/// <param name="seasons">Сервіс абонементів: резервує закріплені місця для нової події.</param>
public sealed class MatchScheduledHandler(TicketingDb db, IConfiguration cfg, ILogger<MatchScheduledHandler> log, FootballClub.Ticketing.Sales.SeasonTicketService seasons) : IIntegrationEventHandler<MatchScheduled>
{
    /// <inheritdoc />
    public async Task HandleAsync(MatchScheduled e, CancellationToken ct)
    {
        if (!e.Venue.Equals("Home", StringComparison.OrdinalIgnoreCase)) return;
        if (await db.SaleEvents.AnyAsync(x => x.MatchId == e.MatchId, ct)) return;
        var stadium = await db.Stadiums.FirstOrDefaultAsync(s => s.IsHome, ct);
        if (stadium is null) { log.LogWarning("Немає домашнього стадіону: подію продажу для матчу {MatchId} не створено", e.MatchId); return; }
        var ev = await SaleEventFactory.CreateAsync(db, stadium.Id, e.MatchId, e.Competition, e.Opponent, e.KickoffAt, null, ct);
        if (cfg.GetValue<bool>("Ticketing:AutoOpenNewSaleEvents") && ev.SaleLimit > 0) { ev.Status = SaleEventStatus.Open; ev.OpensAt = DateTimeOffset.UtcNow; }
        await seasons.IssueForNewEventAsync(ev, ct);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Обробка <c>core.match.rescheduled</c>: оновлює час початку.</summary>
/// <param name="db">Контекст.</param>
public sealed class MatchRescheduledHandler(TicketingDb db) : IIntegrationEventHandler<MatchRescheduled>
{
    /// <inheritdoc />
    public async Task HandleAsync(MatchRescheduled e, CancellationToken ct)
    {
        var ev = await db.SaleEvents.FirstOrDefaultAsync(x => x.MatchId == e.MatchId, ct);
        if (ev is null) return;
        ev.KickoffAt = e.NewKickoffAt; ev.PostponedTo = null;
        if (ev.Status == SaleEventStatus.Postponed) ev.Status = SaleEventStatus.Paused;
        if (ev.ClosesAt is null || ev.ClosesAt > e.NewKickoffAt || ev.ClosesAt == e.OldKickoffAt) ev.ClosesAt = e.NewKickoffAt;
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Обробка <c>core.match.suspended</c>: призупиняє відкритий продаж.</summary>
/// <param name="db">Контекст.</param>
public sealed class MatchSuspendedHandler(TicketingDb db) : IIntegrationEventHandler<MatchSuspended>
{
    /// <inheritdoc />
    public async Task HandleAsync(MatchSuspended e, CancellationToken ct)
    {
        var ev = await db.SaleEvents.FirstOrDefaultAsync(x => x.MatchId == e.MatchId, ct);
        if (ev is null || ev.Status != SaleEventStatus.Open) return;
        ev.Status = SaleEventStatus.Paused; ev.PausedByMatch = true;
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Обробка <c>core.match.resumed</c>: відновлює продаж, призупинений через матч.</summary>
/// <param name="db">Контекст.</param>
public sealed class MatchResumedHandler(TicketingDb db) : IIntegrationEventHandler<MatchResumed>
{
    /// <inheritdoc />
    public async Task HandleAsync(MatchResumed e, CancellationToken ct)
    {
        var ev = await db.SaleEvents.FirstOrDefaultAsync(x => x.MatchId == e.MatchId, ct);
        if (ev is null || ev.Status != SaleEventStatus.Paused || !ev.PausedByMatch) return;
        ev.Status = SaleEventStatus.Open; ev.PausedByMatch = false;
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Обробка <c>core.match.postponed</c>: статус події → Postponed (рішення власників квитків — M5.4).</summary>
/// <param name="db">Контекст.</param>
/// <param name="svc">Сервіс наслідків перенесення для квитків.</param>
public sealed class MatchPostponedHandler(TicketingDb db, FootballClub.Ticketing.Sales.PostponementService svc) : IIntegrationEventHandler<MatchPostponed>
{
    /// <inheritdoc />
    public async Task HandleAsync(MatchPostponed e, CancellationToken ct)
    {
        var ev = await db.SaleEvents.FirstOrDefaultAsync(x => x.MatchId == e.MatchId, ct);
        if (ev is null || ev.Status == SaleEventStatus.Cancelled) return;
        if (ev.Status == SaleEventStatus.Postponed) { ev.PostponedTo = e.NewKickoffAt; await db.SaveChangesAsync(ct); return; }
        ev.Status = SaleEventStatus.Postponed; ev.PostponedTo = e.NewKickoffAt;
        await svc.OnPostponedAsync(ev, ct);
        await db.SaveChangesAsync(ct);
    }
}

/// <summary>Обробка <c>core.match.cancelled</c>: статус події → Cancelled (повернення коштів — M5.4).</summary>
/// <param name="db">Контекст.</param>
/// <param name="svc">Сервіс наслідків скасування для квитків.</param>
public sealed class MatchCancelledHandler(TicketingDb db, FootballClub.Ticketing.Sales.PostponementService svc) : IIntegrationEventHandler<MatchCancelled>
{
    /// <inheritdoc />
    public async Task HandleAsync(MatchCancelled e, CancellationToken ct)
    {
        var ev = await db.SaleEvents.FirstOrDefaultAsync(x => x.MatchId == e.MatchId, ct);
        if (ev is null) return;
        if (ev.Status == SaleEventStatus.Cancelled) return;
        ev.Status = SaleEventStatus.Cancelled;
        await svc.OnCancelledAsync(ev, ct);
        await db.SaveChangesAsync(ct);
    }
}
