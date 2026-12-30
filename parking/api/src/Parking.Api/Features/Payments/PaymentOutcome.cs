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
/// active or is extended, and it is reached only with a status that surely came from the PSP, never because the driver returned to the site.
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

    /// <param name="order">Locked by the caller and loaded by <see cref="OrderLoading.LoadParking"/>. The caller saves the changes.</param>
    public OutcomeResult Apply(ParkingOrder order, PspTransaction transaction, StatusChangeSource source, DateTime now)
    {
        // Special case 1: the parking is given only for exactly the price that this order has.
        if (!transaction.IsAbout(order))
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
    /// <param name="order">Locked by the caller and loaded by <see cref="OrderLoading.LoadParking"/>. The caller saves the changes.</param>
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
        db.RecordChange(order.SessionId, HistoryEntityType.Order, order.Id, OrderStatus.PendingPayment, order.Status, source, details, now);

        // An extension that was not paid changes nothing: the time paid before stays valid.
        if (order.Extension is { } extension)
        {
            extension.Reject(now);
            db.RecordChange(order.SessionId, HistoryEntityType.Extension, extension.Id, ExtensionStatus.Pending, extension.Status, source, "The order was not paid.", now);
            return;
        }

        order.Session.CancelUnpaid();
        db.RecordChange(order.SessionId, HistoryEntityType.Session, order.SessionId, SessionStatus.Pending, order.Session.Status, source, "The order was not paid.", now);
    }

    private void LogChange(ParkingOrder order) =>
        logger.LogInformation("Order {MerchantOrderId} is {OrderStatus}, session {SessionId} is {SessionStatus}",
            order.MerchantOrderId, order.Status, order.SessionId, order.Session.Status);

    /// <returns>Why the paid parking could not be given. Null when it was given.</returns>
    private string? StartParking(ParkingOrder order, StatusChangeSource source, DateTime now)
    {
        var started = order.Session.StartPaidParking(order.PaidAt!.Value, order.DurationMinutes, now);
        var reason = started ? null : "The confirmation came after the paid time had passed.";
        db.RecordChange(order.SessionId, HistoryEntityType.Session, order.SessionId, SessionStatus.Pending, order.Session.Status, source, reason, now);
        return reason;
    }

    /// <returns>Why the paid time could not be added. Null when it was added.</returns>
    private string? ExtendParking(ParkingOrder order, SessionExtension extension, StatusChangeSource source, DateTime now)
    {
        var reason = order.Session.ExtendPaid(extension, order, order.Session.Zone, now) switch
        {
            null => null,
            ExtensionRejection.PaidTooLate => "The payment came after its deadline.",
            ExtensionRejection.ConfirmedTooLate => "The confirmation came after the extended time had passed.",
            ExtensionRejection.NoLongerAllowed => "The zone rules no longer allow the extension.",
            var other => throw new InvalidOperationException($"Unknown rejection {other}."),
        };
        db.RecordChange(order.SessionId, HistoryEntityType.Extension, extension.Id, ExtensionStatus.Pending, extension.Status, source, reason, now);
        return reason;
    }

    private void Pay(ParkingOrder order, PspTransaction transaction, StatusChangeSource source, DateTime now)
    {
        var paidAt = transaction.AcquirerTimestamp!.Value.UtcDateTime;
        order.MarkPaid(transaction.GlobalTransactionId!, paidAt);
        db.RecordChange(order.SessionId, HistoryEntityType.Order, order.Id, OrderStatus.PendingPayment, order.Status, source, null, now);

        var reason = order.Extension is { } extension
            ? ExtendParking(order, extension, source, now)
            : StartParking(order, source, now);

        if (reason is not null)
        {
            order.RequestRefund(Guid.NewGuid().ToString("N"), now);
            db.RecordChange(order.SessionId, HistoryEntityType.Refund, order.Id, RefundStatus.None, order.RefundStatus, source, null, now);
            logger.LogWarning("The parking of order {MerchantOrderId} could not be given, a refund is needed: {Reason}", order.MerchantOrderId, reason);
        }
    }
}
