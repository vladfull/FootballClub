using FootballClub.BuildingBlocks.Web;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.Ticketing;

/// <summary>Тіло запиту анонімізації.</summary>
/// <param name="Pseudonym">Псевдонім, яким замінюються персональні поля.</param>
public sealed record AnonymizeRequest(string Pseudonym);

/// <summary>
/// Внутрішні API персональних даних вболівальників для Core. Доступні лише сервісному клієнту зі scope <c>privacy.internal</c>
/// і недоступні через шлюз (шлях <c>/internal</c>): Core не читає БД Ticketing, а отримує дані через ці ендпоїнти.
/// </summary>
public static class PrivacyEndpoints
{
    /// <summary>Домен, у який перетворюється пошта анонімізованого вболівальника.</summary>
    public const string AnonymousDomain = "anonymized.invalid";

    /// <summary>Мапить <c>/internal/v1/privacy/*</c>.</summary>
    /// <param name="app">Маршрутизатор.</param>
    public static void MapPrivacyEndpoints(this Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/internal/v1/privacy").RequireAuthorization(Policies.PrivacyInternal);

        g.MapGet("subjects/{id:guid}/export", async (Guid id, TicketingDb db, CancellationToken ct) =>
        {
            var fan = await db.Fans.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct);
            if (fan is null) return Microsoft.AspNetCore.Http.Results.NotFound();
            var orders = await db.Orders.AsNoTracking().Where(o => o.FanId == id).OrderBy(o => o.CreatedAt)
                .Select(o => new { o.Id, status = o.Status.ToString(), o.TotalAmount, o.Currency, o.CreatedAt, o.PaidAt, items = o.Items.Count }).ToListAsync(ct);
            var tickets = await db.Tickets.AsNoTracking().Where(t => t.FanId == id).OrderBy(t => t.CreatedAt)
                .Select(t => new { t.Id, t.SaleEventId, t.Price, status = t.Status.ToString(), t.CreatedAt, t.UsedAt }).ToListAsync(ct);
            var membership = await db.Memberships.AsNoTracking().Where(m => m.FanId == id).Select(m => new { m.IsActive, m.JoinedAt, m.LeftAt }).FirstOrDefaultAsync(ct);
            var ledger = await db.LoyaltyLedger.AsNoTracking().Where(l => l.FanId == id).OrderBy(l => l.CreatedAt)
                .Select(l => new { kind = l.Kind.ToString(), l.Points, l.Note, l.CreatedAt }).ToListAsync(ct);
            return Microsoft.AspNetCore.Http.Results.Ok(new
            {
                profile = new { fan.Id, fan.Email, fan.DisplayName, fan.Phone, fan.Language, fan.MarketingConsent, fan.ConsentChangedAt, fan.CreatedAt },
                orders, tickets, membership, loyalty = ledger,
            });
        });

        g.MapPost("subjects/{id:guid}/anonymize", async (Guid id, AnonymizeRequest body, TicketingDb db, CancellationToken ct) =>
        {
            var fan = await db.Fans.FirstOrDefaultAsync(f => f.Id == id, ct);
            if (fan is null) return Microsoft.AspNetCore.Http.Results.NotFound();
            var email = $"{body.Pseudonym}@{AnonymousDomain}";
            if (fan.Email == email) return Microsoft.AspNetCore.Http.Results.Ok(new { changed = 0 });
            fan.Email = email; fan.DisplayName = body.Pseudonym; fan.Phone = null; fan.MarketingConsent = false; fan.ConsentChangedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
            return Microsoft.AspNetCore.Http.Results.Ok(new { changed = 1 });
        });

        g.MapGet("inactive-fans", async (DateTimeOffset before, TicketingDb db, CancellationToken ct) =>
        {
            var anon = "@" + AnonymousDomain;
            var ids = await db.Fans.AsNoTracking().Where(f => f.Email == null || !f.Email.EndsWith(anon))
                .Where(f => f.CreatedAt < before
                    && !db.Orders.Any(o => o.FanId == f.Id && o.CreatedAt >= before)
                    && !db.LoyaltyLedger.Any(l => l.FanId == f.Id && l.CreatedAt >= before)
                    && !db.Tickets.Any(t => t.FanId == f.Id && (t.UsedAt ?? t.CreatedAt) >= before))
                .Select(f => f.Id).Take(500).ToListAsync(ct);
            return Microsoft.AspNetCore.Http.Results.Ok(ids);
        });
    }
}
