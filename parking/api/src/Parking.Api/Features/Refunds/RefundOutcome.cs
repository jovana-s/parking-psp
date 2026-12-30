using Parking.Api.Features.Payments;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Domain;

namespace Parking.Api.Features.Refunds;

/// <summary>
/// Saves how a refund ended, whether the PSP told it (webhook) or the parking system asked. The order stays PAID, because the
/// driver did pay; only its refund status changes.
/// </summary>
public sealed class RefundOutcome(ParkingDbContext db, ILogger<RefundOutcome> logger)
{
    /// <summary>The PSP's messages about a refund: the money was given back, or the refund failed.</summary>
    public static bool IsAboutRefund(string? eventType, PspTransaction transaction) =>
        eventType == "refund.failed" ? transaction.Refund?.Status == "FAILED" : transaction.Status == "REFUNDED";

    /// <param name="order">Locked by the caller and loaded by <see cref="OrderLoading.LoadParking"/>. The caller saves the changes.</param>
    public OutcomeResult Apply(ParkingOrder order, PspTransaction transaction, StatusChangeSource source, DateTime now)
    {
        if (!transaction.IsAbout(order))
        {
            logger.LogCritical("Refund of order {MerchantOrderId} refused: it describes transaction {TransactionId} over {Amount} {Currency}",
                order.MerchantOrderId, transaction.TransactionId, transaction.Amount, transaction.Currency);
            return OutcomeResult.Mismatch;
        }

        return Apply(order, transaction.Status == "REFUNDED", transaction.Refund?.FailureReason, source, now);
    }

    /// <param name="order">Locked by the caller and loaded by <see cref="OrderLoading.LoadParking"/>. The caller saves the changes.</param>
    public OutcomeResult Apply(ParkingOrder order, bool isMoneyReturned, string? failureReason, StatusChangeSource source, DateTime now)
    {
        var outcome = isMoneyReturned ? RefundStatus.Completed : RefundStatus.Failed;
        if (order.RefundStatus == outcome)
        {
            return OutcomeResult.AlreadyKnown;
        }

        if (order.RefundStatus != RefundStatus.Requested)
        {
            logger.LogCritical("Refund outcome {Outcome} of order {MerchantOrderId} contradicts its refund status {RefundStatus}",
                outcome, order.MerchantOrderId, order.RefundStatus);
            return OutcomeResult.Conflict;
        }

        order.EndRefund(isMoneyReturned);
        db.RecordChange(order.SessionId, HistoryEntityType.Refund, order.Id, RefundStatus.Requested, order.RefundStatus, source, failureReason, now);

        if (isMoneyReturned && order.Extension is { } extension)
        {
            extension.MarkRefunded();
            db.RecordChange(order.SessionId, HistoryEntityType.Extension, extension.Id, ExtensionStatus.Rejected, extension.Status, source, null, now);
        }

        // After a failed refund a person has to help the driver, so it must be noticed.
        logger.Log(isMoneyReturned ? LogLevel.Information : LogLevel.Error,
            "Refund of order {MerchantOrderId} is {RefundStatus} {FailureReason}", order.MerchantOrderId, order.RefundStatus, failureReason);
        return OutcomeResult.Applied;
    }
}
