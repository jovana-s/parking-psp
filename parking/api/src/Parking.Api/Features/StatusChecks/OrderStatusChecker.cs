using Microsoft.EntityFrameworkCore;
using Parking.Api.Features.Payments;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Domain;

namespace Parking.Api.Features.StatusChecks;

/// <summary>
/// Asks the PSP how the payment of one order ended when no webhook came (special cases 2, 3 and 5). The outcome is never
/// guessed: without a certain answer nothing changes and the check is repeated later.
/// </summary>
public sealed class OrderStatusChecker(
    ParkingDbContext db, IPspClient psp, PaymentOutcome outcome, TimeProvider clock, ILogger<OrderStatusChecker> logger)
{
    public async Task Check(Guid orderId, CancellationToken ct)
    {
        try
        {
            // Read without a lock, because no lock may wait for the PSP.
            var order = await db.ParkingOrders.AsNoTracking().SingleAsync(o => o.Id == orderId, ct);
            if (order.Status != OrderStatus.PendingPayment)
            {
                return;
            }

            // The time is read before the question: only then is "unknown" certainly an answer from after the deadline.
            var isTooLateToPay = order.IsTooLateToPay(clock.GetUtcNow().UtcDateTime);
            var transaction = await psp.GetTransaction(order.MerchantOrderId, ct);

            if (transaction is null ? isTooLateToPay : PaymentOutcome.IsFinal(transaction))
            {
                await Apply(orderId, transaction, ct);
            }
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            // It is unknown how the payment ended, so the order keeps waiting for the next check.
            logger.LogWarning(exception, "The payment of order {OrderId} could not be checked", orderId);
        }
    }

    /// <param name="transaction">Null when the PSP does not know the order and it can no longer be paid.</param>
    private async Task Apply(Guid orderId, PspTransaction? transaction, CancellationToken ct)
    {
        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);

        // Locked like for a webhook: if one comes at the same time, the second of the two sees what the first one saved.
        var order = await db.ParkingOrders
            .FromSql($"SELECT * FROM parking_orders WHERE id = {orderId} FOR UPDATE")
            .SingleAsync(ct);
        await db.Entry(order).Reference(o => o.Session).LoadAsync(ct);

        var now = clock.GetUtcNow().UtcDateTime;
        if (transaction is null)
        {
            outcome.ExpireUnknown(order, now);
        }
        else
        {
            outcome.Apply(order, transaction, StatusChangeSource.StatusCheck, now);
        }

        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
    }
}
