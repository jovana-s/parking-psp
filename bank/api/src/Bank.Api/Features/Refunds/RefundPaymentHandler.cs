using System.Data;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Refunds;

/// <summary>Body of POST /api/v1/refunds. Every field is nullable, so that a missing one gets a clear validation error.</summary>
public sealed record RefundPaymentCommand(Guid? GlobalTransactionId, decimal? Amount, string? Currency, string? Reason);

/// <param name="Status">Always COMPLETED: a refund is carried out at once or refused with an error.</param>
public sealed record RefundResponse(Guid RefundId, string Status, DateTime CompletedAt);

/// <summary>
/// Gives the whole amount of an approved payment back to the account it was reserved on. Idempotent: a request repeated with
/// the same key gets the refund that was already made, and a second refund of the same payment is refused.
/// </summary>
public sealed class RefundPaymentHandler(BankDbContext db, TimeProvider clock, ILogger<RefundPaymentHandler> logger)
{
    public async Task<Result<RefundResponse>> Handle(Guid pspClientId, string? idempotencyKey, RefundPaymentCommand command, CancellationToken ct)
    {
        if (!Guid.TryParse(idempotencyKey, out var key)
            || command is not { GlobalTransactionId: { } globalTransactionId, Amount: { } amount, Currency.Length: 3, Reason.Length: > 0 and <= 50 }
            || !command.Reason.All(c => char.IsAsciiLetterUpper(c) || c == '_'))
        {
            return new Error(ErrorType.Validation, "invalid_request",
                "The Idempotency-Key header (UUID), globalTransactionId, amount, currency and reason (capital letters and _) are required.");
        }

        // Another PSP's payment looks the same as one that does not exist, so the answer reveals nothing.
        var transactionId = await (
                from t in db.BankTransactions
                join payment in db.PaymentRequests on t.PaymentRequestId equals payment.Id
                join merchant in db.Merchants on payment.MerchantRef equals merchant.Id
                where t.GlobalTransactionId == globalTransactionId && merchant.PspClientId == pspClientId
                select (Guid?)t.Id)
            .SingleOrDefaultAsync(ct);
        if (transactionId is null)
        {
            return new Error(ErrorType.NotFound, "unknown_transaction", "The transaction does not exist.");
        }

        await using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);

        // Locked until the commit: of two simultaneous refunds of one payment the second one waits here, and then sees the first one.
        var transaction = await db.BankTransactions
            .FromSql($"SELECT * FROM bank_transactions WHERE id = {transactionId} FOR UPDATE")
            .SingleAsync(ct);

        if (await db.Refunds.AsNoTracking().SingleOrDefaultAsync(r => r.BankTransactionId == transaction.Id, ct) is { } existing)
        {
            return existing.IdempotencyKey == key
                ? ToResponse(existing)
                : new Error(ErrorType.Conflict, "already_refunded", "The transaction is already refunded.");
        }

        if (transaction.Status != BankTransactionStatus.Approved)
        {
            return Refuse(transaction, "not_refundable", "Only an approved transaction can be refunded.");
        }

        if (amount != transaction.Amount || command.Currency != transaction.Currency)
        {
            return Refuse(transaction, "amount_mismatch", "The amount or currency is not the one of the transaction.");
        }

        var hold = await db.Holds.SingleAsync(h => h.BankTransactionId == transaction.Id, ct);
        var refund = transaction.Refund(hold, key, command.Reason, ToMilliseconds(clock.GetUtcNow().UtcDateTime));
        db.Refunds.Add(refund);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_refunds_idempotency_key"))
        {
            return new Error(ErrorType.Conflict, "idempotency_key_reused", "The Idempotency-Key is already used for another refund.");
        }

        await Release(hold, ct);
        await dbTransaction.CommitAsync(ct);

        logger.LogInformation("Bank transaction {TransactionId} was refunded: {Amount} {Currency}, reason {Reason} (refund {RefundId})",
            transaction.Id, refund.Amount, refund.Currency, refund.Reason, refund.Id);
        return ToResponse(refund);
    }

    /// <summary>One UPDATE, like the reservation in PayByCard: a payment from the same account at the same moment is not lost.</summary>
    private async Task Release(Hold hold, CancellationToken ct)
    {
        var updated = await db.Accounts
            .Where(a => a.Id == hold.AccountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Reserved, a => a.Reserved - hold.Amount), ct);
        if (updated != 1)
        {
            throw new InvalidOperationException($"The account of hold {hold.Id} was not found.");
        }
    }

    // A refused refund is not saved, so it does not block a later correct one.
    private Error Refuse(BankTransaction transaction, string code, string message)
    {
        logger.LogWarning("A refund of bank transaction {TransactionId} with status {Status} was refused: {Code}",
            transaction.Id, transaction.Status, code);
        return new Error(ErrorType.Rejected, code, message);
    }

    private static RefundResponse ToResponse(Refund refund) => new(refund.Id, "COMPLETED", refund.CompletedAt);

    // The contract with the PSP uses milliseconds. Without this a repeated request would get a slightly different time from the database.
    private static DateTime ToMilliseconds(DateTime utc) => new(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
}
