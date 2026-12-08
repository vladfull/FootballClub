using System.Net;
using System.Text;
using System.Text.Json;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using FootballClub.IntegrationEvents;
using FootballClub.Ticketing.Venue;
using Microsoft.Extensions.Logging;
using QRCoder;

namespace FootballClub.Ticketing.Sales;

/// <summary>Квиток у даних сповіщення.</summary>
/// <param name="Id">Квиток.</param>
/// <param name="Sector">Код сектора.</param>
/// <param name="Row">Ряд.</param>
/// <param name="Number">Місце.</param>
/// <param name="Price">Ціна.</param>
/// <param name="Qr">Токен QR.</param>
public sealed record NotifiedTicket(Guid Id, string Sector, int Row, int Number, decimal Price, string Qr);

/// <summary>Формування запитів на сповіщення.</summary>
public static class Notifier
{
    /// <summary>Ключ шаблону: квитки куплено.</summary>
    public const string Purchased_ = "ticket.purchased";
    /// <summary>Ключ шаблону: матч перенесено — потрібне рішення.</summary>
    public const string PostponedDecision = "ticket.postponed.decision";
    /// <summary>Ключ шаблону: кошти повернено.</summary>
    public const string Refunded = "ticket.refunded";
    /// <summary>Ключ шаблону: матч скасовано, кошти повернуто.</summary>
    public const string CancelledRefund = "ticket.cancelled.refund";

    /// <summary>Лист про купівлю квитків (з QR).</summary>
    /// <param name="corr">Кореляція.</param>
    /// <param name="fan">Вболівальник.</param>
    /// <param name="ev">Подія продажу.</param>
    /// <param name="order">Замовлення.</param>
    /// <param name="tickets">Квитки.</param>
    /// <param name="seats">Дані місць.</param>
    public static NotificationRequested Purchased(Guid corr, Fan fan, SaleEvent ev, Order order, IEnumerable<Ticket> tickets, IEnumerable<HoldService.SeatPriceRow> seats)
    {
        var map = seats.ToDictionary(s => s.SeatId);
        var list = tickets.Select(t => new NotifiedTicket(t.Id, map[t.SeatId].SectorCode, map[t.SeatId].Row, map[t.SeatId].Number, t.Price, t.QrToken)).ToList();
        return Email(corr, Purchased_, fan, ev, new Dictionary<string, string>
        {
            ["orderId"] = order.Id.ToString(), ["total"] = order.TotalAmount.ToString("0.00"), ["tickets"] = JsonSerializer.Serialize(list),
        });
    }

    /// <summary>Загальний лист за шаблоном з даними матчу.</summary>
    /// <param name="corr">Кореляція.</param>
    /// <param name="key">Ключ шаблону.</param>
    /// <param name="fan">Вболівальник.</param>
    /// <param name="ev">Подія продажу.</param>
    /// <param name="extra">Додаткові дані шаблону.</param>
    public static NotificationRequested Email(Guid corr, string key, Fan fan, SaleEvent ev, Dictionary<string, string> extra)
    {
        var data = new Dictionary<string, string>(extra)
        {
            ["language"] = fan.Language, ["opponent"] = ev.Opponent, ["competition"] = ev.Competition, ["kickoffAt"] = ev.KickoffAt.ToString("O"),
        };
        if (ev.PostponedTo is not null) data["newDate"] = ev.PostponedTo.Value.ToString("O");
        return new NotificationRequested(Guid.CreateVersion7(), DateTimeOffset.UtcNow, corr, "email", key, [fan.Email!], data);
    }
}

/// <summary>Ticketing.Notifier: споживає <c>ticketing.notification.requested</c> і надсилає листи/SMS.</summary>
/// <param name="email">Відправник пошти.</param>
/// <param name="sms">Відправник SMS.</param>
/// <param name="log">Журнал.</param>
public sealed class NotificationRequestedHandler(IEmailSender email, ISmsSender sms, ILogger<NotificationRequestedHandler> log) : IIntegrationEventHandler<NotificationRequested>
{
    /// <inheritdoc />
    public async Task HandleAsync(NotificationRequested e, CancellationToken ct)
    {
        var (subject, body) = Templates.Render(e.TemplateKey, e.Data);
        foreach (var to in e.Recipients)
        {
            if (e.Channel == "sms") { await sms.SendAsync(to, Templates.Plain(subject, e.Data), ct); continue; }
            await email.SendAsync(to, subject, body, ct);
            log.LogInformation("Лист {Template} надіслано", e.TemplateKey);
        }
    }
}

/// <summary>Локалізовані (uk/en) шаблони листів. HTML, QR вбудовано як PNG data-URI.</summary>
public static class Templates
{
    private static readonly Dictionary<string, (string Uk, string En)> Subjects = new()
    {
        [Notifier.Purchased_] = ("Ваші квитки на матч проти {opponent}", "Your tickets for the match against {opponent}"),
        [Notifier.PostponedDecision] = ("Матч проти {opponent} перенесено — оберіть рішення", "The match against {opponent} was postponed — please choose"),
        [Notifier.Refunded] = ("Кошти за квитки повернено", "Your ticket refund was issued"),
        [Notifier.CancelledRefund] = ("Матч проти {opponent} скасовано — кошти повернуто", "The match against {opponent} was cancelled — refund issued"),
    };

    private static string T(IReadOnlyDictionary<string, string> d, string s)
    {
        foreach (var (k, v) in d) s = s.Replace("{" + k + "}", v);
        return s;
    }

    private static string Fmt(IReadOnlyDictionary<string, string> d, string key, bool uk)
    {
        if (!d.TryGetValue(key, out var v) || !DateTimeOffset.TryParse(v, out var dt)) return "";
        return dt.ToUniversalTime().ToString("dd.MM.yyyy HH:mm 'UTC'");
    }

    /// <summary>Тема й HTML-тіло листа.</summary>
    /// <param name="key">Ключ шаблону.</param>
    /// <param name="d">Дані.</param>
    public static (string Subject, string Body) Render(string key, IReadOnlyDictionary<string, string> d)
    {
        var uk = !d.TryGetValue("language", out var lang) || lang != "en";
        var (su, se) = Subjects.GetValueOrDefault(key, (key, key));
        var subject = T(d, uk ? su : se);
        static string h(string? s) => WebUtility.HtmlEncode(s) ?? "";
        var sb = new StringBuilder("<html><body style=\"font-family:sans-serif\">");
        sb.Append($"<h2>{h(subject)}</h2>");
        sb.Append($"<p>{h(d.GetValueOrDefault("competition", ""))}: <b>{h(d.GetValueOrDefault("opponent", ""))}</b>, {Fmt(d, "kickoffAt", uk)}</p>");
        switch (key)
        {
            case Notifier.Purchased_:
                sb.Append(uk ? "<p>Дякуємо за купівлю! Покажіть QR-код на вході.</p>" : "<p>Thank you for your purchase! Show the QR code at the gate.</p>");
                foreach (var t in JsonSerializer.Deserialize<List<NotifiedTicket>>(d["tickets"]) ?? [])
                {
                    sb.Append($"<div style=\"margin:12px 0\"><b>{(uk ? "Сектор" : "Sector")} {h(t.Sector)}, {(uk ? "ряд" : "row")} {t.Row}, {(uk ? "місце" : "seat")} {t.Number}</b> — {t.Price:0.00} UAH<br/>");
                    sb.Append($"<img alt=\"QR\" width=\"180\" height=\"180\" src=\"data:image/png;base64,{Convert.ToBase64String(QrPng(t.Qr))}\"/><br/><code>{h(t.Qr)}</code></div>");
                }
                sb.Append($"<p>{(uk ? "Разом" : "Total")}: {h(d.GetValueOrDefault("total", ""))} UAH</p>");
                break;
            case Notifier.PostponedDecision:
                sb.Append(uk ? $"<p>Матч перенесено{(d.ContainsKey("newDate") ? " на " + Fmt(d, "newDate", uk) : "; нову дату буде оголошено")}. Ви можете залишити квиток або повернути кошти.</p>"
                             : $"<p>The match was postponed{(d.ContainsKey("newDate") ? " to " + Fmt(d, "newDate", uk) : "; the new date will be announced")}. You can keep your ticket or get a refund.</p>");
                sb.Append($"<p><a href=\"{h(d.GetValueOrDefault("decisionUrl", "#"))}\">{(uk ? "Обрати рішення" : "Choose")}</a></p>");
                break;
            case Notifier.Refunded:
            case Notifier.CancelledRefund:
                sb.Append(uk ? $"<p>Кошти ({h(d.GetValueOrDefault("amount", ""))} UAH) повернено на спосіб оплати.</p>" : $"<p>{h(d.GetValueOrDefault("amount", ""))} UAH was refunded to your payment method.</p>");
                break;
        }
        sb.Append("</body></html>");
        return (subject, sb.ToString());
    }

    /// <summary>Короткий текст для SMS.</summary>
    /// <param name="subject">Тема.</param>
    /// <param name="d">Дані.</param>
    public static string Plain(string subject, IReadOnlyDictionary<string, string> d) => d.TryGetValue("decisionUrl", out var u) ? $"{subject}: {u}" : subject;

    /// <summary>PNG-зображення QR-коду для токена.</summary>
    /// <param name="token">Токен.</param>
    public static byte[] QrPng(string token)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(token, QRCodeGenerator.ECCLevel.M);
        return new PngByteQRCode(data).GetGraphic(6);
    }

    /// <summary>SVG-зображення QR-коду для токена.</summary>
    /// <param name="token">Токен.</param>
    public static string QrSvg(string token)
    {
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(token, QRCodeGenerator.ECCLevel.M);
        return new SvgQRCode(data).GetGraphic(6);
    }
}
