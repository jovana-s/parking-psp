using Microsoft.EntityFrameworkCore;
using Psp.Api.Features.Payments;
using Psp.Api.Features.Webhooks;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.StatusChecks;

/// <summary>
/// Finds out how one transaction ended when nobody told the PSP: the callback was lost, or the customer left without paying
/// (special cases 2, 3 and 5). Called by the background job, and when the customer returns before the outcome is known.
/// The outcome is never guessed: without a certain answer nothing changes and the check is repeated later.
/// </summary>
public sealed class TransactionStatusChecker(
    PspDbContext db,
    IEnumerable<IPaymentMethodPlugin> plugins,
    SecretProtector protector,
    PaymentOutcomeRecorder outcomes,
    WebhookOutbox webhooks,
    TimeProvider clock,
    ILogger<TransactionStatusChecker> logger)
{
    public async Task Check(Guid transactionId, CancellationToken ct)
    {
        try
        {
            // Read without a lock, because no lock may wait for the payment service.
            var transaction = await db.Transactions.AsNoTracking().SingleAsync(t => t.Id == transactionId, ct);
            switch (transaction.Status)
            {
                // No payment service knows about it, so there is nobody to ask.
                case TransactionStatus.Initiated when transaction.IsPastDeadline(clock.GetUtcNow().UtcDateTime):
                    await Expire(transaction, TransactionEventSource.System, ct);
                    break;

                case TransactionStatus.AwaitingPayment:
                    await AskPaymentService(transaction, ct);
                    break;
            }
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            // It is unknown how the payment ended, so the transaction keeps waiting for the next check.
            logger.LogWarning(exception, "The status of transaction {TransactionId} could not be checked", transactionId);
        }
    }

    private async Task AskPaymentService(Transaction transaction, CancellationToken ct)
    {
        // Also when the merchant has switched the method off in the meantime: a payment that was started must be finished.
        var method = await db.ClientPaymentMethods.AsNoTracking()
            .Where(m => m.ClientId == transaction.ClientId && m.PaymentMethodId == transaction.PaymentMethodId)
            .Select(m => new { m.PaymentMethodId, m.PaymentMethod.Code, m.ConfigEncrypted })
            .SingleAsync(ct);
        var settings = protector.Unprotect(
            method.ConfigEncrypted, SecretPurposes.PaymentMethodConfig(transaction.ClientId, method.PaymentMethodId));

        var status = await plugins.Single(p => p.Code == method.Code).GetStatus(
            new PaymentContext(transaction.Id, transaction.Amount, transaction.Currency, transaction.ExpiresAt, settings), ct);

        if (status.Outcome is { } outcome)
        {
            await outcomes.Record(outcome, TransactionEventSource.StatusCheck, ct);
        }
        else if (status.IsFinal)
        {
            await Expire(transaction, TransactionEventSource.StatusCheck, ct);
        }
    }

    private async Task Expire(Transaction seen, TransactionEventSource source, CancellationToken ct)
    {
        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);
        var transaction = await db.Transactions
            .FromSql($"SELECT * FROM transactions WHERE id = {seen.Id} FOR UPDATE")
            .SingleAsync(ct);

        // Until the lock, somebody else may have changed it: the customer chose a method at the last moment, or a callback came.
        // Then the reason to expire it is no longer valid.
        if (transaction.Status != seen.Status)
        {
            logger.Log(transaction.Status == TransactionStatus.Success ? LogLevel.Critical : LogLevel.Information,
                "Transaction {TransactionId} did not expire, because it is {Status} in the meantime", transaction.Id, transaction.Status);
            return;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        transaction.Expire(source, now);
        await webhooks.AddStatusChange(transaction, now, ct);
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
        logger.LogInformation("Transaction {TransactionId} expired: nothing was charged", transaction.Id);
    }
}
