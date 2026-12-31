using System.Data;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Audit;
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
public sealed class RefundPaymentHandler(BankDbContext db, TimeProvider clock, AuditLog auditLog, ILogger<RefundPaymentHandler> logger)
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
            return await Refuse("not_refundable", "Only an approved transaction can be refunded.");
        }

        if (amount != transaction.Amount || command.Currency != transaction.Currency)
        {
            return await Refuse("amount_mismatch", "The amount or currency is not the one of the transaction.");
        }

        var hold = await db.Holds.SingleAsync(h => h.BankTransactionId == transaction.Id, ct);
        var refund = transaction.Refund(hold, key, command.Reason, clock.GetUtcNow().UtcDateTime.ToMilliseconds());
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

        // A refused refund is not saved, so it does not block a later correct one. Only the audit log remembers it.
        async Task<Error> Refuse(string code, string message)
        {
            var pspId = await db.PspClients.Where(p => p.Id == pspClientId).Select(p => p.PspId).SingleAsync(ct);
            await auditLog.Add(AuditAction.RefundRefused, $"psp:{pspId}", $"payment:{globalTransactionId}", succeeded: false, code, ct);
            await dbTransaction.CommitAsync(ct);
            return new Error(ErrorType.Rejected, code, message);
        }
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

    private static RefundResponse ToResponse(Refund refund) => new(refund.Id, "COMPLETED", refund.CompletedAt);
}
