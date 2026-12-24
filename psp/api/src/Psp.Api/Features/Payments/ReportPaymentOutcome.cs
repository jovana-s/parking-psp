using Microsoft.EntityFrameworkCore;
using Psp.Api.Features.Webhooks;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Payments;

/// <summary>Saves how a payment ended: AWAITING_PAYMENT becomes SUCCESS or FAILED, together with its history row and the message for the merchant.</summary>
public sealed class ReportPaymentOutcomeHandler(
    PspDbContext db, AmountSigner amountSigner, WebhookOutbox webhooks, TimeProvider clock, ILogger<ReportPaymentOutcomeHandler> logger) : IPaymentOutcomes
{
    public async Task<OutcomeReceipt> Report(PaymentOutcome outcome, CancellationToken ct)
    {
        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);

        // Locked like in ChoosePaymentMethod: of two messages about the same transaction the second one waits here,
        // and then sees what the first one saved.
        var transaction = await db.Transactions
            .FromSql($"SELECT * FROM transactions WHERE id = {outcome.TransactionId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new InvalidOperationException($"Transaction {outcome.TransactionId} of a reported payment does not exist.");

        // Special case 1: the merchant is told about a payment only if exactly the agreed amount was charged for exactly
        // this order. The signature also covers the order ID, so the payment cannot be moved to another order in the database.
        if (outcome.Amount != transaction.Amount || outcome.Currency != transaction.Currency || !amountSigner.IsUnchanged(transaction))
        {
            logger.LogCritical(
                "Outcome {GlobalTransactionId} of transaction {TransactionId} refused: reported {ReportedAmount} {ReportedCurrency}, expected {Amount} {Currency}",
                outcome.GlobalTransactionId, transaction.Id, outcome.Amount, outcome.Currency, transaction.Amount, transaction.Currency);
            return OutcomeReceipt.AmountMismatch;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var result = outcome.IsPaid
            ? transaction.MarkSucceeded(outcome.GlobalTransactionId, outcome.AcquirerTimestamp, TransactionEventSource.PaymentCallback, now)
            : transaction.MarkFailed(outcome.GlobalTransactionId, outcome.AcquirerTimestamp,
                $"Declined: {outcome.DeclineReason ?? "no reason given"}.", TransactionEventSource.PaymentCallback, now);

        if (result == TransitionResult.Rejected)
        {
            logger.LogCritical("Outcome {GlobalTransactionId} (paid: {IsPaid}) contradicts transaction {TransactionId} with status {Status}",
                outcome.GlobalTransactionId, outcome.IsPaid, transaction.Id, transaction.Status);
            return OutcomeReceipt.Conflict;
        }

        if (result == TransitionResult.Applied)
        {
            await webhooks.AddStatusChange(transaction, now, ct);
        }

        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);

        logger.LogInformation("Outcome of transaction {TransactionId}: {Status} ({Result})", transaction.Id, transaction.Status, result);
        return OutcomeReceipt.Accepted;
    }
}
