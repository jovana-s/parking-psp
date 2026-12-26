using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Domain;

namespace Parking.Api.Features.Payments;

public enum OutcomeResult
{
    /// <summary>The order and its session changed.</summary>
    Applied,

    /// <summary>The order already has this outcome.</summary>
    AlreadyKnown,

    /// <summary>The PSP describes another amount, currency or transaction than the order. Nothing was changed.</summary>
    Mismatch,

    /// <summary>The order already ended differently. Nothing was changed.</summary>
    Conflict,
}

/// <summary>
/// Turns the PSP's final status into the status of the order and its session. This is the only place where parking becomes
/// active, and it is reached only with a status that surely came from the PSP, never because the driver returned to the site.
/// </summary>
public sealed class PaymentOutcome(ParkingDbContext db, ILogger<PaymentOutcome> logger)
{
    /// <summary>Statuses that end a payment. A successful one must also say when and under which ID it was paid.</summary>
    public static bool IsFinal(PspTransaction transaction) => transaction.Status switch
    {
        "SUCCESS" => transaction is { GlobalTransactionId.Length: > 0 and <= 64, AcquirerTimestamp: not null },
        "FAILED" or "ERROR" or "EXPIRED" => transaction.GlobalTransactionId is null or { Length: <= 64 },
        _ => false,
    };

    /// <param name="order">Locked by the caller and loaded with its session. The caller saves the changes.</param>
    public OutcomeResult Apply(ParkingOrder order, PspTransaction transaction, StatusChangeSource source, DateTime now)
    {
        // Special case 1: the parking is given only for exactly the price that this order has.
        if (transaction.Amount != order.Amount || transaction.Currency != order.Currency
            || (order.PspTransactionId is not null && transaction.TransactionId != order.PspTransactionId))
        {
            logger.LogCritical(
                "Outcome of order {MerchantOrderId} refused: transaction {TransactionId} over {ReportedAmount} {ReportedCurrency}, expected {ExpectedTransactionId} over {Amount} {Currency}",
                order.MerchantOrderId, transaction.TransactionId, transaction.Amount, transaction.Currency,
                order.PspTransactionId, order.Amount, order.Currency);
            return OutcomeResult.Mismatch;
        }

        var outcome = transaction.Status switch
        {
            "SUCCESS" => OrderStatus.Paid,
            "FAILED" or "ERROR" => OrderStatus.Failed,
            "EXPIRED" => OrderStatus.Expired,
            _ => throw new ArgumentException($"Status {transaction.Status} is not final.", nameof(transaction)),
        };

        if (order.Status != OrderStatus.PendingPayment)
        {
            if (order.Status == outcome && order.GlobalTransactionId == transaction.GlobalTransactionId)
            {
                return OutcomeResult.AlreadyKnown;
            }

            logger.LogCritical("Outcome {Outcome} of order {MerchantOrderId} contradicts its status {Status}",
                transaction.Status, order.MerchantOrderId, order.Status);
            return OutcomeResult.Conflict;
        }

        // The link was lost if the PSP's answer to the order never arrived.
        order.PspTransactionId ??= transaction.TransactionId;

        if (outcome == OrderStatus.Paid)
        {
            Pay(order, transaction, source, now);
        }
        else
        {
            EndUnpaid(order, outcome, transaction.GlobalTransactionId, source, $"PSP status {transaction.Status}.", now);
        }

        LogChange(order);
        return OutcomeResult.Applied;
    }

    /// <summary>
    /// The PSP does not know the order and it is too late to pay it, so nothing was or will be charged. An order that has
    /// ended in the meantime stays as it is.
    /// </summary>
    /// <param name="order">Locked by the caller and loaded with its session. The caller saves the changes.</param>
    public void ExpireUnknown(ParkingOrder order, DateTime now)
    {
        if (order.Status != OrderStatus.PendingPayment)
        {
            return;
        }

        if (order.PspTransactionId is not null)
        {
            // The PSP once opened this transaction, so its data was lost or the parking system asks as another merchant.
            logger.LogCritical("The PSP no longer knows transaction {TransactionId} of order {MerchantOrderId}",
                order.PspTransactionId, order.MerchantOrderId);
        }

        EndUnpaid(order, OrderStatus.Expired, null, StatusChangeSource.StatusCheck, "The PSP does not know the order.", now);
        LogChange(order);
    }

    private void EndUnpaid(
        ParkingOrder order, OrderStatus outcome, string? globalTransactionId, StatusChangeSource source, string details, DateTime now)
    {
        order.MarkNotPaid(outcome, globalTransactionId);
        Record(order.SessionId, HistoryEntityType.Order, order.Id, OrderStatus.PendingPayment, order.Status, source, details, now);
        order.Session.CancelUnpaid();
        Record(order.SessionId, HistoryEntityType.Session, order.SessionId, SessionStatus.Pending, order.Session.Status, source, "The order was not paid.", now);
    }

    private void LogChange(ParkingOrder order) =>
        logger.LogInformation("Order {MerchantOrderId} is {OrderStatus}, session {SessionId} is {SessionStatus}",
            order.MerchantOrderId, order.Status, order.SessionId, order.Session.Status);

    private void Pay(ParkingOrder order, PspTransaction transaction, StatusChangeSource source, DateTime now)
    {
        var paidAt = transaction.AcquirerTimestamp!.Value.UtcDateTime;
        order.MarkPaid(transaction.GlobalTransactionId!, paidAt);
        Record(order.SessionId, HistoryEntityType.Order, order.Id, OrderStatus.PendingPayment, order.Status, source, null, now);

        var started = order.Session.StartPaidParking(paidAt, order.DurationMinutes, now);
        Record(order.SessionId, HistoryEntityType.Session, order.SessionId, SessionStatus.Pending, order.Session.Status, source,
            started ? null : "The confirmation came after the paid time had passed.", now);

        if (!started)
        {
            order.RequestRefund(Guid.NewGuid().ToString("N"));
            Record(order.SessionId, HistoryEntityType.Refund, order.Id, RefundStatus.None, order.RefundStatus, source, null, now);
            logger.LogWarning("Order {MerchantOrderId} was paid too late to give the parking: a refund is needed", order.MerchantOrderId);
        }
    }

    private void Record<TStatus>(
        Guid sessionId, HistoryEntityType type, Guid entityId, TStatus from, TStatus to, StatusChangeSource source, string? details, DateTime now)
        where TStatus : struct, Enum =>
        db.StatusHistory.Add(new StatusHistoryEntry
        {
            SessionId = sessionId,
            EntityType = type,
            EntityId = entityId,
            FromStatus = UpperSnakeEnumConverter<TStatus>.ToText(from),
            ToStatus = UpperSnakeEnumConverter<TStatus>.ToText(to),
            Source = source,
            Details = details,
            OccurredAt = now,
        });
}
