using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Psp.Plugins.Abstractions;

namespace Psp.BankIntegration;

/// <summary>Body of the bank's callback, as in the contract. Every field is nullable, so that a missing one is noticed.</summary>
public sealed record BankCallback(
    string? EventId,
    string? MerchantId,
    string? Stan,
    DateTimeOffset? PspTimestamp,
    string? Status,
    string? GlobalTransactionId,
    DateTimeOffset? AcquirerTimestamp,
    decimal? Amount,
    string? Currency,
    string? DeclineReason);

/// <summary>
/// Receives how a payment ended in the bank: checks the bank's signature, finds the transaction and reports the outcome to the core.
/// </summary>
public sealed class BankCallbackHandler(
    BankRequestStore requests, IPaymentOutcomes outcomes, IOptions<BankOptions> options, TimeProvider clock, ILogger<BankCallbackHandler> logger)
{
    /// <summary>Callbacks are small. A larger body is not read into memory.</summary>
    private const int MaxBodyBytes = 16 * 1024;

    public async Task<IResult> Handle(HttpRequest request, CancellationToken ct)
    {
        // The signature covers the exact bytes, so they are read and checked before they are understood as JSON.
        if (await ReadBody(request, ct) is not { } body || !IsSignedByBank(request, body))
        {
            // The same answer for every reason, so the caller cannot learn which check failed.
            logger.LogWarning("Rejected a bank callback without a valid signature (key {KeyId})", request.Headers[RequestSignature.KeyIdHeader].ToString());
            return Problem(StatusCodes.Status401Unauthorized, "invalid_signature", "The request signature is missing or not valid.");
        }

        if (Parse(body) is not
            {
                EventId.Length: > 0, MerchantId.Length: > 0, Stan.Length: 6, PspTimestamp: { } pspTimestamp,
                Status: "APPROVED" or "DECLINED", GlobalTransactionId.Length: > 0 and <= 64, AcquirerTimestamp: { } acquirerTimestamp,
                Amount: { } amount, Currency.Length: 3,
            } callback)
        {
            return Problem(StatusCodes.Status400BadRequest, "invalid_request", "The callback does not have the agreed content.");
        }

        var bankRequest = await requests.Find(callback.MerchantId, callback.Stan, pspTimestamp.UtcDateTime, ct);
        if (bankRequest is null)
        {
            return Problem(StatusCodes.Status404NotFound, "unknown_payment", "The PSP did not open this payment.");
        }

        var receipt = await outcomes.Report(
            new PaymentOutcome(bankRequest.TransactionId, callback.Status == "APPROVED", callback.GlobalTransactionId,
                acquirerTimestamp.UtcDateTime, amount, callback.Currency, callback.DeclineReason),
            ct);

        return receipt switch
        {
            // Also for an outcome that was already known, so the bank does not send it again.
            OutcomeReceipt.Accepted => Results.Ok(),
            OutcomeReceipt.AmountMismatch => Problem(
                StatusCodes.Status422UnprocessableEntity, "amount_mismatch", "The amount or currency is not the one the PSP asked for."),
            _ => Problem(StatusCodes.Status409Conflict, "outcome_conflict", "The payment already has a different outcome."),
        };
    }

    private bool IsSignedByBank(HttpRequest request, byte[] body)
    {
        var timestamp = request.Headers[RequestSignature.TimestampHeader].ToString();
        var isRecent = long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && Math.Abs(clock.GetUtcNow().ToUnixTimeSeconds() - seconds) <= RequestSignature.AllowedClockDifference.TotalSeconds;

        // The bank is the only sender and has one key, so the key ID is only logged.
        return isRecent && RequestSignature.Matches(
            Convert.FromBase64String(options.Value.CallbackSecret),
            RequestSignature.CanonicalString(request.Method, $"{request.PathBase}{request.Path}{request.QueryString}", timestamp, body),
            request.Headers[RequestSignature.SignatureHeader].ToString());
    }

    private static async Task<byte[]?> ReadBody(HttpRequest request, CancellationToken ct)
    {
        var buffer = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        return length <= MaxBodyBytes ? buffer[..length] : null;
    }

    private static BankCallback? Parse(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<BankCallback>(body, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static IResult Problem(int status, string code, string title) =>
        Results.Problem(title: title, statusCode: status, extensions: new Dictionary<string, object?> { ["code"] = code });
}

public static class BankCallbackEndpoints
{
    /// <summary>
    /// The address the PSP gave the bank at registration. Anonymous only for the merchants' authentication: the caller is
    /// the bank, and the handler checks its signature before anything else.
    /// </summary>
    public static IEndpointRouteBuilder MapBankCallbacks(this IEndpointRouteBuilder app)
    {
        app.MapPost("/bank/callbacks", (HttpRequest request, BankCallbackHandler handler, CancellationToken ct) => handler.Handle(request, ct))
            .AllowAnonymous()
            .WithTags("Bank");
        return app;
    }
}
