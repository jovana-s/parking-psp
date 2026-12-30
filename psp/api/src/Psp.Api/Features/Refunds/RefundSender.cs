using Microsoft.EntityFrameworkCore;
using Psp.Api.Features.Payments;
using Psp.Api.Features.Webhooks;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Refunds;

/// <summary>
/// Sends one refund to the payment service and saves the answer: the transaction becomes REFUNDED, or SUCCESS again if the
/// refund was refused. Without a certain answer nothing changes, and the same refund is sent again later.
/// </summary>
public sealed class RefundSender(
    PspDbContext db, PaymentPlugins plugins, WebhookOutbox webhooks, TimeProvider clock, ILogger<RefundSender> logger)
{
    public async Task Send(Guid refundId, CancellationToken ct)
    {
        try
        {
            // Read without a lock, because no lock may wait for the payment service.
            var refund = await db.Refunds.AsNoTracking().SingleAsync(r => r.Id == refundId, ct);
            if (refund.Status != RefundStatus.Pending)
            {
                return;
            }

            var transaction = await db.Transactions.AsNoTracking().SingleAsync(t => t.Id == refund.TransactionId, ct);
            var (plugin, context) = await plugins.Find(transaction, ct);
            var result = await plugin.Refund(context, new RefundRequest(refund.Id, transaction.GlobalTransactionId!, refund.Reason), ct);
            await Save(refund, result, ct);
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            // It is unknown whether the money was given back, so the refund keeps waiting for the next attempt.
            logger.LogWarning(exception, "Refund {RefundId} could not be sent", refundId);
        }
    }

    private async Task Save(Refund sent, RefundResult result, CancellationToken ct)
    {
        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);

        // The transaction is locked first, as everywhere, and it protects its refunds too.
        var transaction = await db.Transactions
            .FromSql($"SELECT * FROM transactions WHERE id = {sent.TransactionId} FOR UPDATE")
            .SingleAsync(ct);
        var refund = await db.Refunds.SingleAsync(r => r.Id == sent.Id, ct);
        if (refund.Status != RefundStatus.Pending)
        {
            return; // Another attempt got the same answer first.
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (result.RefusalReason is null)
        {
            refund.Complete(now);
            transaction.CompleteRefund(TransactionEventSource.System, now);
            await webhooks.AddStatusChange(transaction, now, ct, refund);
            logger.LogInformation("Refund {RefundId} of transaction {TransactionId} is completed", refund.Id, transaction.Id);
        }
        else
        {
            refund.Fail(result.RefusalReason);
            transaction.RejectRefund(result.RefusalReason, TransactionEventSource.System, now);
            await webhooks.AddRefundFailed(transaction, refund, now, ct);
            // Somebody paid and gets neither the service nor the money, so a person has to look at it.
            logger.LogError("Refund {RefundId} of transaction {TransactionId} failed: {Reason}", refund.Id, transaction.Id, result.RefusalReason);
        }

        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
    }
}
