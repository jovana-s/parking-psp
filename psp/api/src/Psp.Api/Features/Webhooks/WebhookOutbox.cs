using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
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
            occurredAt = ToContractTime(now),
            transaction = new
            {
                transactionId = transaction.Id,
                merchantOrderId = transaction.MerchantOrderId,
                status = UpperSnakeEnumConverter<TransactionStatus>.ToText(transaction.Status),
                amount = transaction.Amount,
                currency = transaction.Currency,
                paymentMethod = methodCode,
                globalTransactionId = transaction.GlobalTransactionId,
                acquirerTimestamp = transaction.AcquirerTimestamp is { } time ? ToContractTime(time) : null,
                expiresAt = ToContractTime(transaction.ExpiresAt),
                refund = (object?)null,
            },
        });

        db.WebhookMessages.Add(new WebhookMessage(eventId, transaction.Id, transaction.ClientId, payload, now));
    }

    // The contract's format: UTC with milliseconds, e.g. 2026-12-18T13:30:00.123Z.
    private static string ToContractTime(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
