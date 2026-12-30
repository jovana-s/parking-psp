using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Features.Refunds;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Domain;

namespace Parking.Api.Features.Payments;

/// <summary>Body of the PSP's webhook, as in the contract.</summary>
public sealed record PspWebhook(string? EventId, string? EventType, PspTransaction? Transaction);

/// <summary>
/// Receives a new transaction status from the PSP. The PSP repeats a message until it gets 200, so the same message can come
/// more than once: it is remembered in inbox_events and processed only the first time.
/// </summary>
public sealed class ReceiveWebhookHandler(
    ParkingDbContext db, PspSignatureVerifier signature, PaymentOutcome payments, RefundOutcome refunds, TimeProvider clock,
    ILogger<ReceiveWebhookHandler> logger)
{
    /// <summary>Webhooks are small. A larger body is not read into memory.</summary>
    private const int MaxBodyBytes = 16 * 1024;

    public async Task<IResult> Handle(HttpRequest request, CancellationToken ct)
    {
        // The signature covers the exact bytes, so they are read and checked before they are understood as JSON.
        if (await ReadBody(request, ct) is not { } body || !signature.IsValid(request, body))
        {
            // The same answer for every reason, so the caller cannot learn which check failed.
            logger.LogWarning("Rejected a webhook without a valid PSP signature");
            return new Error(ErrorType.Unauthorized, "invalid_signature", "The request signature is missing or not valid.").ToHttpResult();
        }

        if (Parse(body) is not
            {
                EventId.Length: > 0 and <= 100, EventType: "transaction.status_changed" or "refund.failed",
                Transaction: { TransactionId.Length: > 0 and <= 64, MerchantOrderId.Length: > 0 and <= 64 } transaction,
            } webhook
            || !(RefundOutcome.IsAboutRefund(webhook.EventType, transaction) || PaymentOutcome.IsFinal(transaction)))
        {
            return new Error(ErrorType.Validation, "invalid_request", "The webhook does not have the agreed content.").ToHttpResult();
        }

        return (await Process(webhook, transaction, ct)).ToHttpResult(_ => Results.Ok());
    }

    private async Task<Result<OutcomeResult>> Process(PspWebhook webhook, PspTransaction transaction, CancellationToken ct)
    {
        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);

        // Locked: of two messages about the same order the second one waits here, and then sees what the first one saved.
        var order = await db.ParkingOrders
            .FromSql($"SELECT * FROM parking_orders WHERE merchant_order_id = {transaction.MerchantOrderId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (order is null)
        {
            return new Error(ErrorType.NotFound, "unknown_order", "The order does not exist.");
        }

        if (await db.InboxEvents.AnyAsync(e => e.EventId == webhook.EventId, ct))
        {
            return OutcomeResult.AlreadyKnown;
        }

        await db.Entry(order).Reference(o => o.Session).LoadAsync(ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var result = RefundOutcome.IsAboutRefund(webhook.EventType, transaction)
            ? refunds.Apply(order, transaction, StatusChangeSource.PspWebhook, now)
            : payments.Apply(order, transaction, StatusChangeSource.PspWebhook, now);

        // Saved together with the changes. A message that contradicts the order changes nothing and stays without processed_at,
        // so it can be found and examined. The PSP still gets 200, because the same message would never be accepted later.
        db.InboxEvents.Add(new InboxEvent
        {
            Id = Guid.CreateVersion7(now),
            EventId = webhook.EventId!,
            EventType = webhook.EventType!,
            MerchantOrderId = order.MerchantOrderId,
            PspTransactionId = transaction.TransactionId!,
            ReceivedAt = now,
            ProcessedAt = result is OutcomeResult.Applied or OutcomeResult.AlreadyKnown ? now : null,
        });
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
        return result;
    }

    private static async Task<byte[]?> ReadBody(HttpRequest request, CancellationToken ct)
    {
        var buffer = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, ct);
        return length <= MaxBodyBytes ? buffer[..length] : null;
    }

    private static PspWebhook? Parse(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<PspWebhook>(body, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
