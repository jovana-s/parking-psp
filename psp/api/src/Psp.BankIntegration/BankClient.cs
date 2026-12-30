using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Psp.Plugins.Abstractions;

namespace Psp.BankIntegration;

/// <summary>The bank's answer: either an open payment or the code of a final refusal.</summary>
public sealed record BankAnswer(string? PaymentId, Uri? PaymentUrl, string? RefusalCode);

/// <summary>How a payment stands in the bank. Every field is nullable, so that a missing one is noticed.</summary>
public sealed record BankPaymentStatus(
    string? Status,
    string? GlobalTransactionId,
    DateTimeOffset? AcquirerTimestamp,
    decimal? Amount,
    string? Currency,
    string? DeclineReason);

/// <summary>Talks to the bank over HTTP, as defined in the PSP–bank contract. Every request is signed with the PSP's key.</summary>
public sealed class BankClient(HttpClient http, IOptions<BankOptions> options, TimeProvider clock)
{
    private const string PaymentsPath = "api/v1/payments";
    private const string RefundsPath = "api/v1/refunds";

    /// <summary>
    /// Opens the payment. Sending the same request again is safe: the bank recognizes the merchant ID, STAN and
    /// timestamp, and returns the same payment.
    /// </summary>
    /// <param name="paymentMethod">What the bank shows to the customer: "CARD" (a form) or "QR" (a code).</param>
    /// <exception cref="HttpRequestException">No usable answer, so it is unknown whether the payment was opened.</exception>
    public async Task<BankAnswer> OpenPayment(BankRequest request, PaymentContext payment, string paymentMethod, CancellationToken ct)
    {
        // The body is turned into bytes once: exactly these bytes are signed and sent.
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            merchantId = request.BankMerchantId,
            stan = request.Stan,
            pspTimestamp = ToContractTime(request.PspTimestamp),
            amount = payment.Amount,
            currency = payment.Currency,
            paymentMethod,
            expiresAt = ToContractTime(payment.ExpiresAt),
        });

        using var message = new HttpRequestMessage(HttpMethod.Post, PaymentsPath) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        Sign(message, body);

        using var response = await http.SendAsync(message, ct);
        if (response.IsSuccessStatusCode)
        {
            var opened = await ReadJson<PaymentResponse>(response, ct);
            return opened is { PaymentId.Length: > 0 }
                && Uri.TryCreate(opened.PaymentUrl, UriKind.Absolute, out var url)
                && url.Scheme is "https" or "http"
                    ? new BankAnswer(opened.PaymentId, url, null)
                    : throw new HttpRequestException("The bank answered without a payment ID or a valid payment address.");
        }

        return new BankAnswer(null, null, await ReadRefusal(response, ct));
    }

    /// <summary>Asks for the status by the key of the request, because the bank's payment ID may never have arrived.</summary>
    /// <returns>Null when the bank does not know the payment.</returns>
    /// <exception cref="HttpRequestException">No usable answer, so the status is unknown.</exception>
    public async Task<BankPaymentStatus?> GetStatus(BankRequest request, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get,
            $"{PaymentsPath}/status?merchantId={Uri.EscapeDataString(request.BankMerchantId)}&stan={request.Stan}" +
            $"&pspTimestamp={Uri.EscapeDataString(ToContractTime(request.PspTimestamp))}");
        Sign(message, []);

        using var response = await http.SendAsync(message, ct);
        if (response.IsSuccessStatusCode)
        {
            return await ReadJson<BankPaymentStatus>(response, ct)
                ?? throw new HttpRequestException("The bank answered without a payment status.");
        }

        // Only the code from the contract means that the bank does not know the payment; a 404 can also come from a proxy.
        var code = (await ReadJson<ProblemResponse>(response, ct))?.Code;
        return response.StatusCode == HttpStatusCode.NotFound && code == "unknown_payment"
            ? null
            : throw new HttpRequestException($"The bank answered {(int)response.StatusCode} ({code}).", null, response.StatusCode);
    }

    /// <summary>Gives the whole amount back. The refund ID is the idempotency key, so sending the same refund again is safe.</summary>
    /// <returns>Null when the money was given back, otherwise the code of the refusal.</returns>
    /// <exception cref="HttpRequestException">No usable answer, so it is unknown whether the money was given back.</exception>
    public async Task<string?> Refund(PaymentContext payment, RefundRequest refund, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            globalTransactionId = refund.GlobalTransactionId,
            amount = payment.Amount,
            currency = payment.Currency,
            reason = refund.Reason,
        });

        using var message = new HttpRequestMessage(HttpMethod.Post, RefundsPath) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Add("Idempotency-Key", refund.RefundId.ToString());
        Sign(message, body);

        using var response = await http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode)
        {
            return await ReadRefusal(response, ct);
        }

        return (await ReadJson<RefundResponse>(response, ct))?.Status == "COMPLETED"
            ? null
            : throw new HttpRequestException("The bank answered without a completed refund.");
    }

    /// <summary>
    /// Only these answers, with a code from the contract, mean that the bank itself refused the request. Anything else (e.g. 401
    /// because of a wrong key, 500, a proxy's error page) says nothing about the payment.
    /// </summary>
    /// <returns>The code of the refusal.</returns>
    private static async Task<string> ReadRefusal(HttpResponseMessage response, CancellationToken ct)
    {
        var code = (await ReadJson<ProblemResponse>(response, ct))?.Code;
        var isFinal = response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound
            or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity;
        return isFinal && code is { Length: > 0 and <= 64 }
            ? code
            : throw new HttpRequestException($"The bank answered {(int)response.StatusCode} ({code}).", null, response.StatusCode);
    }

    private void Sign(HttpRequestMessage message, byte[] body)
    {
        var pathAndQuery = new Uri(http.BaseAddress!, message.RequestUri!).PathAndQuery;
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var canonical = RequestSignature.CanonicalString(message.Method.Method, pathAndQuery, timestamp, body);

        message.Headers.Add(RequestSignature.KeyIdHeader, options.Value.KeyId);
        message.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        message.Headers.Add(RequestSignature.SignatureHeader,
            RequestSignature.Compute(Convert.FromBase64String(options.Value.Secret), canonical));
    }

    // The contract's format: UTC with milliseconds, e.g. 2026-12-18T13:30:00.123Z.
    private static string ToContractTime(DateTime utc) =>
        utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static async Task<T?> ReadJson<T>(HttpResponseMessage response, CancellationToken ct) where T : class
    {
        try
        {
            return await response.Content.ReadFromJsonAsync<T>(ct);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record PaymentResponse(string? PaymentId, string? PaymentUrl);

    private sealed record RefundResponse(string? Status);

    private sealed record ProblemResponse(string? Code);
}
