using Microsoft.Extensions.Options;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Parking.Api.Infrastructure.Psp;

/// <summary>The PSP refused the request or did not answer properly. The caller treats it as "try again later".</summary>
public sealed class PspException(string message, int? statusCode = null, string? code = null) : Exception(message)
{
    public int? StatusCode { get; } = statusCode;
    public string? Code { get; } = code;
}

/// <summary>
/// Talks to the PSP over HTTP. Every request is signed with the parking system's key, and the order ID is also the
/// Idempotency-Key, so sending the same order again is always safe: the PSP returns the same transaction.
/// </summary>
public sealed class PspClient(HttpClient http, IOptions<PspOptions> options, TimeProvider clock, ILogger<PspClient> logger) : IPspClient
{
    private const string TransactionsPath = "api/v1/transactions";
    private const string RefundsPath = "api/v1/refunds";

    /// <summary>The codes from the contract that mean the PSP will never accept the refund. Anything else is worth another attempt.</summary>
    private static readonly string[] FinalRefundRefusals =
        ["unknown_transaction", "already_refunded", "not_refundable", "amount_mismatch", "idempotency_key_reused"];

    public async Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct)
    {
        // The body is turned into bytes once: exactly these bytes are signed and sent.
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            merchantOrderId = request.MerchantOrderId,
            amount = request.Amount,
            currency = request.Currency,
            merchantTimestamp = ToContractTime(request.MerchantTimestampUtc),
            expiresAt = ToContractTime(request.ExpiresAtUtc),
        });

        using var message = new HttpRequestMessage(HttpMethod.Post, TransactionsPath) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Add("Idempotency-Key", request.MerchantOrderId);
        Sign(message, body);

        using var response = await http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode)
        {
            var code = await ReadErrorCode(response, ct);
            logger.LogWarning("PSP refused order {MerchantOrderId}: {StatusCode} {Code}",
                request.MerchantOrderId, (int)response.StatusCode, code);
            throw new PspException($"The PSP answered {(int)response.StatusCode} ({code}).", (int)response.StatusCode, code);
        }

        var transaction = await response.Content.ReadFromJsonAsync<TransactionResponse>(ct);
        if (transaction is not { TransactionId: { Length: > 0 }, PaymentUrl: { Length: > 0 } })
        {
            throw new PspException("The PSP answered without a transaction ID or payment link.");
        }

        return new PspPayment(transaction.TransactionId, transaction.PaymentUrl);
    }

    public async Task<PspTransaction?> GetTransaction(string merchantOrderId, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(
            HttpMethod.Get, $"{TransactionsPath}?merchantOrderId={Uri.EscapeDataString(merchantOrderId)}");
        Sign(message, body: []);

        using var response = await http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode)
        {
            // Only this code means that the PSP looked for the order. Another 404 can come e.g. from a wrong address.
            var code = await ReadErrorCode(response, ct);
            return response.StatusCode == HttpStatusCode.NotFound && code == "unknown_transaction"
                ? null
                : throw new PspException($"The PSP answered {(int)response.StatusCode} ({code}).", (int)response.StatusCode, code);
        }

        var transaction = await response.Content.ReadFromJsonAsync<PspTransaction>(ct);
        return transaction is { TransactionId.Length: > 0 and <= 64 } && transaction.MerchantOrderId == merchantOrderId
            ? transaction
            : throw new PspException("The PSP answered with another transaction than the one that was asked for.");
    }

    public async Task<PspRefund> RequestRefund(RefundRequest request, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            merchantOrderId = request.MerchantOrderId,
            amount = request.Amount,
            currency = request.Currency,
            reason = "SERVICE_NOT_PROVIDED",
        });

        using var message = new HttpRequestMessage(HttpMethod.Post, RefundsPath) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Add("Idempotency-Key", request.IdempotencyKey);
        Sign(message, body);

        using var response = await http.SendAsync(message, ct);
        if (!response.IsSuccessStatusCode)
        {
            var code = await ReadErrorCode(response, ct);
            return FinalRefundRefusals.Contains(code)
                ? new PspRefund("FAILED", $"The PSP refused the refund: {code}.")
                : throw new PspException($"The PSP answered {(int)response.StatusCode} ({code}).", (int)response.StatusCode, code);
        }

        return await response.Content.ReadFromJsonAsync<PspRefund>(ct) is { Status: "PENDING" or "COMPLETED" or "FAILED" } refund
            ? refund
            : throw new PspException("The PSP answered without the status of the refund.");
    }

    private void Sign(HttpRequestMessage message, byte[] body)
    {
        var psp = options.Value;
        var pathAndQuery = new Uri(http.BaseAddress!, message.RequestUri!).PathAndQuery;
        var timestamp = RequestSigner.UnixTimestamp(clock.GetUtcNow());
        var canonical = RequestSigner.CanonicalString(message.Method.Method, pathAndQuery, timestamp, body);

        message.Headers.Add(RequestSigner.KeyIdHeader, psp.KeyId);
        message.Headers.Add(RequestSigner.TimestampHeader, timestamp);
        message.Headers.Add(RequestSigner.SignatureHeader, RequestSigner.Sign(Convert.FromBase64String(psp.Secret), canonical));
    }

    // The contract's format: UTC with milliseconds, e.g. 2026-12-18T13:29:58.004Z.
    private static string ToContractTime(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static async Task<string?> ReadErrorCode(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return problem.TryGetProperty("code", out var code) ? code.GetString() : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record TransactionResponse(string TransactionId, string PaymentUrl);
}
