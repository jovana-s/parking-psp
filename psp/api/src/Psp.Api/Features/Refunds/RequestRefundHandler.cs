using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Features.Transactions;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;

namespace Psp.Api.Features.Refunds;

/// <summary>Body of POST /api/v1/refunds. Every field is nullable, so that a missing one gets a clear validation error.</summary>
public sealed record RequestRefundCommand(string? MerchantOrderId, decimal? Amount, string? Currency, string? Reason);

/// <summary>
/// Accepts a merchant's request to give the money of a paid transaction back. The payment service is not asked here: the
/// refund is saved and <see cref="RefundWorker"/> sends it, so it is not lost when the payment service is unavailable.
/// Idempotent: a request repeated with the same key gets the same refund, with its current status.
/// </summary>
public sealed class RequestRefundHandler(PspDbContext db, AmountSigner amountSigner, TimeProvider clock, ILogger<RequestRefundHandler> logger)
{
    public async Task<Result<RefundDetails>> Handle(Guid clientId, string? idempotencyKey, RequestRefundCommand command, CancellationToken ct)
    {
        if (!Guid.TryParse(idempotencyKey, out var key)
            || command is not { MerchantOrderId.Length: > 0 and <= 64, Amount: { } amount, Currency.Length: 3, Reason.Length: > 0 and <= 50 }
            || !command.Reason.All(c => char.IsAsciiLetterUpper(c) || c == '_'))
        {
            return new Error(ErrorType.Validation, "invalid_request",
                "The Idempotency-Key header (UUID), merchantOrderId, amount, currency and reason (capital letters and _) are required.");
        }

        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);

        // Locked until the commit: of two simultaneous refunds of one transaction the second one waits here, and then sees the
        // first one. Another merchant's transaction looks the same as one that does not exist, so the answer reveals nothing.
        var transaction = await db.Transactions
            .FromSql($"SELECT * FROM transactions WHERE client_id = {clientId} AND merchant_order_id = {command.MerchantOrderId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (transaction is null)
        {
            return new Error(ErrorType.NotFound, "unknown_transaction", "The transaction does not exist.");
        }

        if (await db.Refunds.AsNoTracking().SingleOrDefaultAsync(r => r.TransactionId == transaction.Id && r.IdempotencyKey == key, ct) is { } same)
        {
            return RefundDetails.From(same);
        }

        // Special case 1: as with a payment, money moves only for exactly the amount and order that the merchant signed.
        if (!amountSigner.IsUnchanged(transaction))
        {
            logger.LogCritical("A refund of transaction {TransactionId} was refused: its amount, currency or order was changed in the database", transaction.Id);
            return new Error(ErrorType.Rejected, "transaction_tampered", "The transaction cannot be confirmed.");
        }

        if (amount != transaction.Amount || command.Currency != transaction.Currency)
        {
            return new Error(ErrorType.Rejected, "amount_mismatch", "The amount or currency is not the one of the transaction.");
        }

        switch (transaction.Status)
        {
            case TransactionStatus.RefundPending:
                return new Error(ErrorType.Conflict, "refund_in_progress", "Another refund of the transaction is in progress.");
            case TransactionStatus.Refunded:
                return new Error(ErrorType.Conflict, "already_refunded", "The transaction is already refunded.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (transaction.RequestRefund(command.Reason, now) != TransitionResult.Applied)
        {
            return new Error(ErrorType.Rejected, "not_refundable", "Only a paid transaction can be refunded.");
        }

        var refund = new Refund(transaction, key, command.Reason, now);
        db.Refunds.Add(refund);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_refunds_idempotency_key"))
        {
            return new Error(ErrorType.Conflict, "idempotency_key_reused", "The Idempotency-Key is already used for another refund.");
        }

        await dbTransaction.CommitAsync(ct);
        logger.LogInformation("Refund {RefundId} of transaction {TransactionId} was requested, reason {Reason}", refund.Id, transaction.Id, refund.Reason);
        return RefundDetails.From(refund);
    }
}
