using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bank.Api.Features.Callbacks;

/// <summary>
/// Tells the PSP how a payment ended, as defined in the contract: a signed POST, up to 3 attempts. The delivery is not
/// guaranteed, so the PSP can also ask for the status.
/// </summary>
public sealed class CallbackSender(
    HttpClient http,
    BankDbContext db,
    SecretProtector protector,
    IOptions<CallbackOptions> options,
    TimeProvider clock,
    ILogger<CallbackSender> logger)
{
    private const int MaxAttempts = 3;

    /// <returns>True when the PSP confirmed that it received the outcome.</returns>
    public async Task<bool> Send(Guid bankTransactionId, CancellationToken ct)
    {
        var callback = await (
                from transaction in db.BankTransactions
                join payment in db.PaymentRequests on transaction.PaymentRequestId equals payment.Id
                join merchant in db.Merchants on payment.MerchantRef equals merchant.Id
                where transaction.Id == bankTransactionId
                select new { Transaction = transaction, Payment = payment, merchant.MerchantId, merchant.PspClient })
            .AsNoTracking()
            .SingleAsync(ct);

        var psp = callback.PspClient;
        var secret = Convert.FromBase64String(protector.Unprotect(psp.CallbackSecretEncrypted, SecretPurposes.CallbackSecret(psp.Id)));

        // The body is turned into bytes once: exactly these bytes are signed and sent, the same in every attempt.
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            // One outcome is one event, so a repeated callback has the same ID.
            eventId = callback.Transaction.Id,
            merchantId = callback.MerchantId,
            stan = callback.Payment.Stan,
            pspTimestamp = ToContractTime(callback.Payment.PspTimestamp),
            paymentId = callback.Payment.PaymentId,
            status = callback.Transaction.Status == BankTransactionStatus.Approved ? "APPROVED" : "DECLINED",
            globalTransactionId = callback.Transaction.GlobalTransactionId,
            acquirerTimestamp = ToContractTime(callback.Transaction.AcquirerTimestamp),
            amount = callback.Transaction.Amount,
            currency = callback.Transaction.Currency,
            declineReason = ToContractReason(callback.Transaction.DeclineReason),
        });

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            if (attempt > 1)
            {
                await Task.Delay(options.Value.RetryDelayMilliseconds * (attempt - 1), ct);
            }

            var answer = await TrySend(Address(psp.CallbackUrl), psp.PspId, secret, body, ct);
            if (answer is HttpStatusCode.OK)
            {
                logger.LogInformation("The outcome of bank transaction {TransactionId} was delivered to {PspId}", bankTransactionId, psp.PspId);
                return true;
            }

            logger.LogWarning("Callback of bank transaction {TransactionId} to {PspId} failed (attempt {Attempt} of {MaxAttempts}): {Answer}",
                bankTransactionId, psp.PspId, attempt, MaxAttempts, answer?.ToString() ?? "no answer");

            // The PSP understood the callback and refused it (4xx), so sending it again would not help.
            if (answer is >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError)
            {
                return false;
            }
        }

        return false;
    }

    /// <returns>Null when there was no answer.</returns>
    private async Task<HttpStatusCode?> TrySend(Uri address, string pspId, byte[] secret, byte[] body, CancellationToken ct)
    {
        // Signed again in every attempt, because the PSP refuses an old signature time.
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var message = new HttpRequestMessage(HttpMethod.Post, address) { Content = new ByteArrayContent(body) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Add(RequestSignature.KeyIdHeader, pspId);
        message.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        message.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            secret, RequestSignature.CanonicalString("POST", address.PathAndQuery, timestamp, body)));

        try
        {
            using var response = await http.SendAsync(message, ct);
            return response.StatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }

    private Uri Address(string callbackUrl)
    {
        var address = new UriBuilder(callbackUrl);
        if (address.Host == "localhost" && !string.IsNullOrEmpty(options.Value.LocalhostAlias))
        {
            address.Host = options.Value.LocalhostAlias;
        }

        return address.Uri;
    }

    // The contract's format: UTC with milliseconds, e.g. 2026-12-18T13:30:00.123Z.
    private static string ToContractTime(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    private static string? ToContractReason(DeclineReason? reason) => reason switch
    {
        null => null,
        DeclineReason.InvalidCardData => "invalid_card_data",
        DeclineReason.CardBlocked => "card_blocked",
        DeclineReason.InsufficientFunds => "insufficient_funds",
        DeclineReason.CurrencyNotSupported => "currency_not_supported",
        _ => throw new InvalidOperationException($"Unknown decline reason {reason}."),
    };
}

public static class CallbackExtensions
{
    public static IServiceCollection AddPspCallbacks(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CallbackOptions>()
            .Bind(configuration.GetSection(CallbackOptions.SectionName))
            .Validate(o => o.IsValid(), "Callbacks: TimeoutSeconds must be 1 to 60 and RetryDelayMilliseconds 0 to 60000.")
            .ValidateOnStart();
        services.AddSingleton<CallbackQueue>();
        services.AddHostedService<CallbackWorker>();
        services.AddHttpClient<CallbackSender>((provider, http) =>
                http.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<CallbackOptions>>().Value.TimeoutSeconds))
            // The outcome goes only to the registered address, never to where that address might redirect.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        return services;
    }
}
