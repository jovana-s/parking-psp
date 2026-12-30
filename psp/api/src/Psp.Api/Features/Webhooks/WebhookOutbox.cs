using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Psp.Api.Features.Transactions;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;

namespace Psp.Api.Features.Webhooks;

/// <summary>Prepares messages for merchants. Nothing is sent here: <see cref="WebhookWorker"/> does that later.</summary>
public sealed class WebhookOutbox(PspDbContext db)
{
    /// <summary>
    /// Adds a message about the current status of the transaction. The caller saves it together with the status change, in
    /// the same database transaction: either both are saved or neither is.
    /// </summary>
    public Task AddStatusChange(Transaction transaction, DateTime now, CancellationToken ct, Refund? refund = null) =>
        Add("transaction.status_changed", transaction, refund, now, ct);

    /// <summary>Adds a message that the money was not given back, so the transaction is still paid. Saved by the caller, as above.</summary>
    public Task AddRefundFailed(Transaction transaction, Refund refund, DateTime now, CancellationToken ct) =>
        Add("refund.failed", transaction, refund, now, ct);

    private async Task Add(string eventType, Transaction transaction, Refund? refund, DateTime now, CancellationToken ct)
    {
        var methodCode = await db.PaymentMethods
            .Where(m => m.Id == transaction.PaymentMethodId)
            .Select(m => m.Code)
            .SingleOrDefaultAsync(ct);

        var eventId = Guid.CreateVersion7(now);
        var payload = JsonSerializer.Serialize(new
        {
            eventId,
            eventType,
            occurredAt = TransactionDetails.ToContractTime(now),
            transaction = TransactionDetails.From(transaction, methodCode, refund),
        }, JsonSerializerOptions.Web);

        db.WebhookMessages.Add(new WebhookMessage(eventId, transaction.Id, transaction.ClientId, payload, now));
    }
}
