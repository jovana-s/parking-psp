using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Domain;

namespace Parking.Api.Features.Payments;

/// <summary>Where the driver goes to pay an order, and until when.</summary>
public sealed record PaymentLinkResponse(
    Guid SessionId,
    decimal Amount,
    string Currency,
    int Minutes,
    string PaymentUrl,
    DateTime PaymentDeadline);

/// <summary>Gets the payment link of an order from the PSP. The same for the first purchase and for an extension.</summary>
public sealed class PaymentStarter(ParkingDbContext db, IPspClient psp, ILogger<PaymentStarter> logger)
{
    private const int MaxIdempotencyKeyLength = 64;

    public static Error? CheckKey(string? idempotencyKey) =>
        string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > MaxIdempotencyKeyLength
            ? new Error(ErrorType.Validation, "idempotency_key_invalid",
                $"The Idempotency-Key header is required (at most {MaxIdempotencyKeyLength} characters).")
            : null;

    /// <summary>A repeated request (e.g. a double click) gets the order that already exists.</summary>
    /// <param name="sessionId">The session that is extended. Null for a new session.</param>
    /// <returns>Null when there is no order with this key.</returns>
    public async Task<Result<PaymentLinkResponse>?> Repeat(string idempotencyKey, Guid userId, Guid? sessionId, CancellationToken ct)
    {
        var order = await db.ParkingOrders.Include(o => o.Session).SingleOrDefaultAsync(o => o.IdempotencyKey == idempotencyKey, ct);
        if (order is null)
        {
            return null;
        }

        var isSameRequest = sessionId is null
            ? order.OrderType == OrderType.New
            : order.OrderType == OrderType.Extension && order.SessionId == sessionId;
        if (order.Session.UserId != userId || !isSameRequest)
        {
            return new Error(ErrorType.Conflict, "idempotency_key_reused", "This Idempotency-Key was already used for another request.");
        }

        // Nothing was charged and this order can no longer be paid. The driver needs a new one, with a new key.
        if (order.Status is OrderStatus.Failed or OrderStatus.Expired)
        {
            return new Error(ErrorType.Conflict, "payment_ended", "This payment has already ended without success. Start a new one.");
        }

        // Without a link the PSP did not answer last time, so it is asked again.
        return order.PaymentUrl is null ? await RequestLink(order, ct) : ToResponse(order);
    }

    /// <param name="order">Already saved, and not locked: no lock may wait for the PSP.</param>
    public async Task<Result<PaymentLinkResponse>> RequestLink(ParkingOrder order, CancellationToken ct)
    {
        PspPayment payment;
        try
        {
            payment = await psp.InitiatePayment(
                new PaymentRequest(order.MerchantOrderId, order.Amount, order.Currency, order.CreatedAt, order.ExpiresAt), ct);
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            // The order stays saved without a link. The same request (same Idempotency-Key) tries again.
            logger.LogWarning(exception, "PSP did not start the payment for order {MerchantOrderId}", order.MerchantOrderId);
            return new Error(ErrorType.Unavailable, "payment_unavailable", "Payment is temporarily unavailable. Try again.");
        }

        order.PspTransactionId = payment.TransactionId;
        order.PaymentUrl = payment.PaymentUrl;
        await db.SaveChangesAsync(ct);

        return ToResponse(order);
    }

    private static PaymentLinkResponse ToResponse(ParkingOrder order) =>
        new(order.SessionId, order.Amount, order.Currency, order.DurationMinutes, order.PaymentUrl!, order.ExpiresAt);
}
