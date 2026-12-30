using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Payments;

public sealed record PaymentResponse(
    Guid SessionId,
    OrderType Type,
    OrderStatus Status,
    decimal Amount,
    string Currency,
    int Minutes,
    string Plate,
    string ZoneCode,
    string ZoneName,
    RefundStatus RefundStatus,
    SessionStatus SessionStatus,
    DateTime? EndsAt);

/// <summary>
/// The payment that the driver returns from. The address the driver comes to says nothing reliable about the outcome, so the
/// page asks for the status saved here. Another driver's order is "not found".
/// </summary>
public sealed class GetPaymentHandler(ParkingDbContext db, TimeProvider clock)
{
    public async Task<Result<PaymentResponse>> Handle(Guid userId, string merchantOrderId, CancellationToken ct)
    {
        var payment = await db.ParkingOrders
            .AsNoTracking()
            .Where(o => o.MerchantOrderId == merchantOrderId && o.Session.UserId == userId)
            .Select(o => new
            {
                Order = o,
                o.Session,
                o.Session.Vehicle.Plate,
                ZoneCode = o.Session.Zone.Code,
                ZoneName = o.Session.Zone.Name,
            })
            .SingleOrDefaultAsync(ct);

        if (payment is null)
        {
            return new Error(ErrorType.NotFound, "payment_not_found", "The payment does not exist.");
        }

        var order = payment.Order;
        return new PaymentResponse(
            order.SessionId, order.OrderType, order.Status, order.Amount, order.Currency, order.DurationMinutes, payment.Plate, payment.ZoneCode, payment.ZoneName,
            order.RefundStatus, payment.Session.EffectiveStatus(clock.GetUtcNow().UtcDateTime), payment.Session.EndsAt);
    }
}
