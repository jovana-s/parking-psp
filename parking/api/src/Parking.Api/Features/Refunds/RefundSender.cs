using Microsoft.EntityFrameworkCore;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Domain;

namespace Parking.Api.Features.Refunds;

/// <summary>
/// Asks the PSP to give the money of one order back. The same request is repeated until the refund ends: the first one starts
/// it, and the next ones only tell how it stands, so they also replace a lost webhook.
/// </summary>
public sealed class RefundSender(
    ParkingDbContext db, IPspClient psp, RefundOutcome outcome, TimeProvider clock, ILogger<RefundSender> logger)
{
    public async Task Send(Guid orderId, CancellationToken ct)
    {
        try
        {
            // Read without a lock, because no lock may wait for the PSP.
            var order = await db.ParkingOrders.AsNoTracking().SingleAsync(o => o.Id == orderId, ct);
            if (order.RefundStatus != RefundStatus.Requested)
            {
                return;
            }

            var refund = await psp.RequestRefund(
                new RefundRequest(order.MerchantOrderId, order.Amount, order.Currency, order.RefundIdempotencyKey!), ct);
            if (refund.Status != "PENDING")
            {
                await Apply(orderId, refund, ct);
            }
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            // It is unknown whether the PSP got the request, so the same one is sent again later.
            logger.LogWarning(exception, "The refund of order {OrderId} could not be sent", orderId);
        }
    }

    private async Task Apply(Guid orderId, PspRefund refund, CancellationToken ct)
    {
        await using var dbTransaction = await db.Database.BeginTransactionAsync(ct);

        // Locked like for a webhook: if one comes at the same time, the second of the two sees what the first one saved.
        var order = await db.ParkingOrders
            .FromSql($"SELECT * FROM parking_orders WHERE id = {orderId} FOR UPDATE")
            .SingleAsync(ct);
        await db.LoadParking(order, ct);

        outcome.Apply(order, refund.Status == "COMPLETED", refund.FailureReason, StatusChangeSource.StatusCheck, clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
    }
}
