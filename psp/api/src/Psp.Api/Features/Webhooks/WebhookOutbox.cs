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
    public async Task AddStatusChange(Transaction transaction, DateTime now, CancellationToken ct)
    {
        var methodCode = await db.PaymentMethods
            .Where(m => m.Id == transaction.PaymentMethodId)
            .Select(m => m.Code)
            .SingleOrDefaultAsync(ct);

        var eventId = Guid.CreateVersion7(now);
        var payload = JsonSerializer.Serialize(new
        {
            eventId,
            eventType = "transaction.status_changed",
            occurredAt = TransactionDetails.ToContractTime(now),
            transaction = TransactionDetails.From(transaction, methodCode),
        }, JsonSerializerOptions.Web);

        db.WebhookMessages.Add(new WebhookMessage(eventId, transaction.Id, transaction.ClientId, payload, now));
    }
}
