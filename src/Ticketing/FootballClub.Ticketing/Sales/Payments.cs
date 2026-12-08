using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace FootballClub.Ticketing.Sales;

/// <summary>Платіж, створений у провайдері.</summary>
/// <param name="PaymentRef">Ідентифікатор платежу в провайдері.</param>
/// <param name="PaymentUrl">Куди переадресувати вболівальника для оплати.</param>
public sealed record PaymentSession(string PaymentRef, string PaymentUrl);

/// <summary>Розібраний зворотний виклик провайдера.</summary>
/// <param name="PaymentRef">Ідентифікатор платежу.</param>
/// <param name="Succeeded">Чи успішна оплата.</param>
public sealed record PaymentCallback(string PaymentRef, bool Succeeded);

/// <summary>Результат повернення коштів.</summary>
/// <param name="Success">Чи виконано повернення.</param>
/// <param name="RefundRef">Ідентифікатор повернення в провайдері.</param>
/// <param name="Error">Помилка (для невдачі).</param>
public sealed record RefundResult(bool Success, string? RefundRef, string? Error = null);

/// <summary>Платіжний адаптер; реальна інтеграція підключається заміною реалізації.</summary>
public interface IPaymentGateway
{
    /// <summary>Ідентифікатор постачальника в URL зворотного виклику (<c>/payments/callback/{provider}</c>).</summary>
    string Provider { get; }

    /// <summary>Створює платіж.</summary>
    /// <param name="orderId">Замовлення.</param>
    /// <param name="amount">Сума.</param>
    /// <param name="currency">Валюта.</param>
    /// <param name="returnUrl">Куди повернути вболівальника після оплати.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<PaymentSession> CreatePaymentAsync(Guid orderId, decimal amount, string currency, string returnUrl, CancellationToken ct = default);

    /// <summary>Перевіряє підпис зворотного виклику й розбирає його; <c>null</c> — підпис недійсний.</summary>
    /// <param name="request">HTTP-запит провайдера.</param>
    Task<PaymentCallback?> VerifyCallbackAsync(HttpRequest request);

    /// <summary>Повертає кошти.</summary>
    /// <param name="paymentRef">Платіж.</param>
    /// <param name="amount">Сума повернення.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<RefundResult> RefundAsync(string paymentRef, decimal amount, CancellationToken ct = default);
}

/// <summary>
/// Фейковий платіжний провайдер: сторінка з кнопками «Успіх»/«Помилка» надсилає підписаний зворотний виклик (HMAC-SHA256).
/// Повернення завжди успішні, якщо не ввімкнено <c>Payments:FakeRefundFails</c> (для тестів повторів).
/// </summary>
/// <param name="cfg">Конфігурація.</param>
public sealed class FakePaymentGateway(Microsoft.Extensions.Configuration.IConfiguration cfg) : IPaymentGateway
{
    /// <inheritdoc />
    public string Provider => "fake";

    private string Secret => cfg["Payments:FakeSecret"] ?? "dev-fake-payment-secret";

    /// <summary>Підписує <c>paymentRef|status</c>.</summary>
    /// <param name="paymentRef">Платіж.</param>
    /// <param name="status">Статус: <c>success</c> або <c>failed</c>.</param>
    public string Sign(string paymentRef, string status) =>
        Convert.ToHexString(HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), Encoding.UTF8.GetBytes($"{paymentRef}|{status}"))).ToLowerInvariant();

    /// <inheritdoc />
    public Task<PaymentSession> CreatePaymentAsync(Guid orderId, decimal amount, string currency, string returnUrl, CancellationToken ct = default)
    {
        var pref = "fake_" + orderId.ToString("N");
        var baseUrl = (cfg["Payments:PublicBaseUrl"] ?? "http://localhost:5000").TrimEnd('/');
        return Task.FromResult(new PaymentSession(pref, $"{baseUrl}/api/v1/ticketing/payments/fake/{pref}"));
    }

    /// <inheritdoc />
    public async Task<PaymentCallback?> VerifyCallbackAsync(HttpRequest request)
    {
        try
        {
            using var doc = await JsonDocument.ParseAsync(request.Body);
            var r = doc.RootElement;
            var pref = r.GetProperty("paymentRef").GetString(); var status = r.GetProperty("status").GetString(); var sig = r.GetProperty("signature").GetString();
            if (pref is null || status is null || sig is null || status is not ("success" or "failed")) return null;
            var ok = CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sig), Encoding.UTF8.GetBytes(Sign(pref, status)));
            return ok ? new PaymentCallback(pref, status == "success") : null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    /// <inheritdoc />
    public Task<RefundResult> RefundAsync(string paymentRef, decimal amount, CancellationToken ct = default) =>
        Task.FromResult(cfg.GetValue<bool>("Payments:FakeRefundFails")
            ? new RefundResult(false, null, "Провайдер недоступний (імітація)")
            : new RefundResult(true, "refund_" + Guid.NewGuid().ToString("N")));
}
