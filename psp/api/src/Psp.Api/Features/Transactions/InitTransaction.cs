using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;

namespace Psp.Api.Features.Transactions;

/// <summary>
/// Body of POST /api/v1/transactions. Every field is nullable so that a missing field gets a clear
/// validation error instead of a default value (e.g. an amount of 0).
/// </summary>
public sealed record InitTransactionCommand(
    string? MerchantOrderId,
    decimal? Amount,
    string? Currency,
    DateTimeOffset? MerchantTimestamp,
    DateTimeOffset? ExpiresAt);

public sealed record InitTransactionResponse(Guid TransactionId, string PaymentUrl, TransactionStatus Status, DateTime ExpiresAt);

/// <param name="Created">False when the same request was sent again and the existing transaction is returned.</param>
public sealed record InitTransactionResult(InitTransactionResponse Transaction, bool Created);

/// <summary>
/// Opens a transaction for the merchant identified by the request signature. Idempotent: the same merchant order
/// always leads to the same transaction (special case 4). The merchant is never taken from the body.
/// </summary>
public sealed class InitTransactionHandler(
    PspDbContext db,
    IOptions<PaymentPageOptions> paymentPage,
    TimeProvider clock,
    ILogger<InitTransactionHandler> logger)
{
    private const int MaxMerchantOrderIdLength = 64;
    private const int PaymentTokenBytes = 16; // 128 bits: cannot be guessed.
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan MaxPaymentWindow = TimeSpan.FromMinutes(60);

    // The currencies the PSP accepts. Each plug-in will declare its own (step 7); both CARD and QR accept these two,
    // QR by converting to RSD.
    private static readonly string[] SupportedCurrencies = ["RSD", "EUR"];

    public async Task<Result<InitTransactionResult>> Handle(
        Guid clientId, string? idempotencyKey, InitTransactionCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;

        if (Validate(command, now) is { } invalid)
        {
            return invalid;
        }

        var merchantOrderId = command.MerchantOrderId!;
        if (idempotencyKey != merchantOrderId)
        {
            return new Error(ErrorType.Validation, "idempotency_key_mismatch",
                "The Idempotency-Key header is required and must be equal to merchantOrderId.");
        }

        var amount = command.Amount!.Value;
        var currency = command.Currency!;
        var merchantTimestamp = ToMilliseconds(command.MerchantTimestamp!.Value);
        var expiresAt = ToMilliseconds(command.ExpiresAt!.Value);

        // A repeated request (double click, lost response) gets the existing transaction, whatever its status.
        if (await FindExisting(clientId, merchantOrderId, ct) is { } existing)
        {
            return SameOrder(existing, amount, currency, expiresAt);
        }

        // Checked after the lookup on purpose: a repeated request for an existing transaction is answered
        // even after its deadline, so the merchant always learns what happened to its order.
        if (expiresAt <= now || expiresAt > now + MaxPaymentWindow)
        {
            return new Error(ErrorType.Rejected, "deadline_passed",
                $"expiresAt must be in the future and at most {MaxPaymentWindow.TotalMinutes:0} minutes from now.");
        }

        var client = await db.Clients.AsNoTracking()
            .Where(c => c.Id == clientId)
            .Select(c => new
            {
                c.Status,
                HasActiveMethod = c.PaymentMethods.Any(m => m.Active && m.PaymentMethod.Enabled),
            })
            .SingleAsync(ct);

        if (client.Status != ClientStatus.Active)
        {
            return new Error(ErrorType.Rejected, "merchant_inactive", "The merchant is suspended.");
        }

        if (!client.HasActiveMethod || !SupportedCurrencies.Contains(currency))
        {
            return new Error(ErrorType.Rejected, "currency_not_supported",
                $"None of the merchant's active payment methods accepts {currency}.");
        }

        var transaction = Transaction.Create(
            clientId, merchantOrderId, amount, currency, merchantTimestamp, expiresAt, NewPaymentToken(), now);
        db.Transactions.Add(transaction);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_transactions_client_id_merchant_order_id"))
        {
            // The same order was opened by a parallel request a moment ago: the unique index let only one through.
            var saved = await FindExisting(clientId, merchantOrderId, ct)
                ?? throw new InvalidOperationException("The transaction that caused the duplicate key was not found.", exception);
            return SameOrder(saved, amount, currency, expiresAt);
        }

        logger.LogInformation("Transaction {TransactionId} opened for order {MerchantOrderId} of client {ClientId}",
            transaction.Id, merchantOrderId, clientId);
        return new InitTransactionResult(ToResponse(transaction), Created: true);
    }

    private static Error? Validate(InitTransactionCommand command, DateTime now)
    {
        if (command.MerchantOrderId is not { Length: > 0 and <= MaxMerchantOrderIdLength } orderId
            || !orderId.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
        {
            return Invalid("merchantOrderId", $"1 to {MaxMerchantOrderIdLength} letters, digits, '-' and '_'");
        }

        if (command.Amount is not { } amount || amount <= 0 || amount > Transaction.MaxAmount || decimal.Round(amount, 2) != amount)
        {
            return Invalid("amount", "a number greater than 0, at most 1000000.00, with at most two decimals");
        }

        if (command.Currency is not { Length: 3 } currency || !currency.All(char.IsAsciiLetterUpper))
        {
            return Invalid("currency", "a three-letter ISO 4217 code in capital letters");
        }

        if (command.MerchantTimestamp is not { } merchantTimestamp || merchantTimestamp.UtcDateTime > now + MaxClockAhead)
        {
            return Invalid("merchantTimestamp", "a UTC time that is not in the future");
        }

        if (command.ExpiresAt is null)
        {
            return Invalid("expiresAt", "a UTC time");
        }

        return null;
    }

    private static Error Invalid(string field, string expected) =>
        new(ErrorType.Validation, "invalid_request", $"{field} must be {expected}.");

    /// <summary>The same order may be sent again only with the same content; anything else is a different order.</summary>
    private Result<InitTransactionResult> SameOrder(Transaction existing, decimal amount, string currency, DateTime expiresAt)
    {
        if (existing.Amount != amount || existing.Currency != currency || existing.ExpiresAt != expiresAt)
        {
            return new Error(ErrorType.Conflict, "order_conflict",
                $"Order {existing.MerchantOrderId} was already opened with a different amount, currency or deadline.");
        }

        return new InitTransactionResult(ToResponse(existing), Created: false);
    }

    private Task<Transaction?> FindExisting(Guid clientId, string merchantOrderId, CancellationToken ct) =>
        db.Transactions.AsNoTracking().SingleOrDefaultAsync(t => t.ClientId == clientId && t.MerchantOrderId == merchantOrderId, ct);

    private InitTransactionResponse ToResponse(Transaction transaction) =>
        new(transaction.Id, paymentPage.Value.UrlFor(transaction.PaymentToken), transaction.Status, transaction.ExpiresAt);

    private static string NewPaymentToken() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(PaymentTokenBytes));

    // The contract uses milliseconds; the database keeps microseconds. Cutting here makes a repeated request
    // compare equal to what was stored.
    private static DateTime ToMilliseconds(DateTimeOffset value)
    {
        var utc = value.UtcDateTime;
        return new DateTime(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }
}
