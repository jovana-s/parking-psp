using System.Buffers.Text;
using System.Security.Cryptography;
using Bank.Api.Common;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.ExchangeRates;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Bank.Api.Features.Payments;

/// <summary>
/// Body of POST /api/v1/payments. Every field is nullable so that a missing field gets a clear
/// validation error instead of a default value (e.g. an amount of 0).
/// </summary>
public sealed record OpenPaymentCommand(
    string? MerchantId,
    string? Stan,
    DateTimeOffset? PspTimestamp,
    decimal? Amount,
    string? Currency,
    string? PaymentMethod,
    DateTimeOffset? ExpiresAt);

public sealed record OpenPaymentResponse(string PaymentId, string PaymentUrl, DateTime ExpiresAt);

/// <param name="Created">False when the same request was sent again and the existing payment is returned.</param>
public sealed record OpenPaymentResult(OpenPaymentResponse Payment, bool Created);

/// <summary>
/// Opens a payment for a merchant of the PSP that signed the request. Idempotent: the same merchant ID, STAN and
/// timestamp always lead to the same payment, so the PSP can safely repeat a request without an answer (special case 2).
/// </summary>
public sealed class OpenPaymentHandler(
    BankDbContext db,
    CurrentExchangeRate exchangeRate,
    IOptions<PaymentPageOptions> paymentPage,
    TimeProvider clock,
    ILogger<OpenPaymentHandler> logger)
{
    private const int PaymentIdBytes = 16; // 128 bits: cannot be guessed.
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxPaymentWindow = TimeSpan.FromMinutes(60);

    public async Task<Result<OpenPaymentResult>> Handle(Guid pspClientId, OpenPaymentCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;

        if (Validate(command, now) is { } invalid)
        {
            return invalid;
        }

        // Another PSP's merchant looks the same as one that does not exist, so the answer reveals nothing.
        var merchant = await db.Merchants.AsNoTracking().Include(m => m.Account)
            .SingleOrDefaultAsync(m => m.MerchantId == command.MerchantId && m.PspClientId == pspClientId, ct);
        if (merchant is null)
        {
            return new Error(ErrorType.NotFound, "unknown_merchant", $"Merchant {command.MerchantId} does not exist.");
        }

        var stan = command.Stan!;
        var pspTimestamp = ToMilliseconds(command.PspTimestamp!.Value);
        var amount = command.Amount!.Value;
        var currency = command.Currency!;
        var payMethod = ParsePayMethod(command.PaymentMethod)!.Value;
        var expiresAt = ToMilliseconds(command.ExpiresAt!.Value);

        // A repeated request (e.g. the first answer was lost) gets the existing payment, even after its deadline.
        if (await FindExisting(merchant.Id, stan, pspTimestamp, ct) is { } existing)
        {
            return SamePayment(existing, amount, currency, payMethod, expiresAt);
        }

        // Nothing is opened after the deadline, so a payment unknown to the bank after it can never be charged.
        if (expiresAt <= now || expiresAt > now + MaxPaymentWindow)
        {
            return new Error(ErrorType.Rejected, "deadline_passed",
                $"expiresAt must be in the future and at most {MaxPaymentWindow.TotalMinutes:0} minutes from now.");
        }

        if (merchant.Status != MerchantStatus.Active)
        {
            return new Error(ErrorType.Rejected, "merchant_inactive", "The merchant is suspended.");
        }

        if (!AccountRules.Currencies.Contains(currency))
        {
            return new Error(ErrorType.Rejected, "currency_not_supported", $"The bank does not support {currency}.");
        }

        // IPS payments exist only in RSD. The rate is read now, so the customer sees the final amount and it never changes.
        ExchangeRate? rate = null;
        if (payMethod == PayMethod.Qr && currency != "RSD" && (rate = await exchangeRate.ToRsd(currency, ct)) is null)
        {
            return new Error(ErrorType.Rejected, "exchange_rate_unavailable", $"There is no current rate from {currency} to RSD.");
        }

        var payment = PaymentRequest.Create(NewPaymentId(), merchant.Id, stan, pspTimestamp, amount, currency, payMethod, expiresAt, now);
        db.PaymentRequests.Add(payment);
        if (payMethod == PayMethod.Qr)
        {
            db.QrPayments.Add(QrPayment.Create(payment, merchant, rate, NewReferenceNumber()));
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_payment_requests_merchant_ref_stan_psp_timestamp"))
        {
            // The same request was processed in parallel a moment ago: the unique index let only one through.
            var saved = await FindExisting(merchant.Id, stan, pspTimestamp, ct)
                ?? throw new InvalidOperationException("The payment that caused the duplicate key was not found.", exception);
            return SamePayment(saved, amount, currency, payMethod, expiresAt);
        }

        // The payment ID is not logged, because it opens the payment page.
        logger.LogInformation("Payment request {RequestId} opened for merchant {MerchantId}, STAN {Stan}",
            payment.Id, command.MerchantId, stan);
        return new OpenPaymentResult(ToResponse(payment), Created: true);
    }

    private static Error? Validate(OpenPaymentCommand command, DateTime now)
    {
        if (command.MerchantId is not { Length: > 0 and <= 32 })
        {
            return Invalid("merchantId", "1 to 32 characters");
        }

        if (command.Stan is not { Length: 6 } stan || !stan.All(char.IsAsciiDigit))
        {
            return Invalid("stan", "exactly 6 digits");
        }

        if (command.PspTimestamp is not { } pspTimestamp || pspTimestamp.UtcDateTime > now + MaxClockAhead)
        {
            return Invalid("pspTimestamp", "a UTC time that is not in the future");
        }

        if (command.Amount is not { } amount || amount <= 0 || amount > PaymentRequest.MaxAmount || decimal.Round(amount, 2) != amount)
        {
            return Invalid("amount", "a number greater than 0, at most 1000000.00, with at most two decimals");
        }

        if (command.Currency is not { Length: 3 } currency || !currency.All(char.IsAsciiLetterUpper))
        {
            return Invalid("currency", "a three-letter ISO 4217 code in capital letters");
        }

        if (ParsePayMethod(command.PaymentMethod) is null)
        {
            return Invalid("paymentMethod", "CARD or QR");
        }

        if (command.ExpiresAt is null)
        {
            return Invalid("expiresAt", "a UTC time");
        }

        return null;
    }

    private static Error Invalid(string field, string expected) =>
        new(ErrorType.Validation, "invalid_request", $"{field} must be {expected}.");

    private static PayMethod? ParsePayMethod(string? text) => text switch
    {
        "CARD" => PayMethod.Card,
        "QR" => PayMethod.Qr,
        _ => null,
    };

    /// <summary>The same request may be sent again only with the same content; anything else is a fault of the PSP.</summary>
    private Result<OpenPaymentResult> SamePayment(
        PaymentRequest existing, decimal amount, string currency, PayMethod payMethod, DateTime expiresAt)
    {
        if (existing.Amount != amount || existing.Currency != currency || existing.PayMethod != payMethod || existing.ExpiresAt != expiresAt)
        {
            logger.LogWarning("STAN {Stan} of payment request {RequestId} was sent again with different content", existing.Stan, existing.Id);
            return new Error(ErrorType.Conflict, "stan_conflict", "The STAN is already used for a different payment.");
        }

        return new OpenPaymentResult(ToResponse(existing), Created: false);
    }

    private Task<PaymentRequest?> FindExisting(Guid merchantRef, string stan, DateTime pspTimestamp, CancellationToken ct) =>
        db.PaymentRequests.AsNoTracking()
            .SingleOrDefaultAsync(p => p.MerchantRef == merchantRef && p.Stan == stan && p.PspTimestamp == pspTimestamp, ct);

    private OpenPaymentResponse ToResponse(PaymentRequest payment) =>
        new(payment.PaymentId, paymentPage.Value.UrlFor(payment.PaymentId), payment.ExpiresAt);

    private static string NewPaymentId() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(PaymentIdBytes));

    // 16 random digits. A repeated number is almost impossible, and the unique index would refuse it.
    private static string NewReferenceNumber() => RandomNumberGenerator.GetString("0123456789", 16);

    // The contract uses milliseconds; the database keeps microseconds. Cutting here makes a repeated request
    // compare equal to what was stored.
    private static DateTime ToMilliseconds(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }
}
