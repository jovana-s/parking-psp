using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Features.Payments;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Sessions;

/// <param name="ExpectedAmount">The price the driver saw. Only compared with the server's price, never charged.</param>
public sealed record StartSessionCommand(Guid ZoneId, Guid VehicleId, int Minutes, decimal ExpectedAmount);

/// <summary>
/// Starts parking: saves a PENDING session with its first order and asks the PSP for a payment link.
/// The session becomes ACTIVE only when the PSP confirms the payment.
/// </summary>
public sealed class StartSessionHandler(
    ParkingDbContext db, PaymentStarter payments, SessionExpiry expiry, TimeProvider clock, ILogger<StartSessionHandler> logger)
{
    public async Task<Result<PaymentLinkResponse>> Handle(
        Guid userId, string? idempotencyKey, StartSessionCommand command, CancellationToken ct)
    {
        if (PaymentStarter.CheckKey(idempotencyKey) is { } keyError)
        {
            return keyError;
        }

        if (await payments.Repeat(idempotencyKey!, userId, sessionId: null, ct) is { } existing)
        {
            return existing;
        }

        if (!await db.Vehicles.AnyAsync(v => v.Id == command.VehicleId && v.UserId == userId, ct))
        {
            return new Error(ErrorType.NotFound, "vehicle_not_found", "The vehicle does not exist.");
        }

        var zone = await db.Zones
            .AsNoTracking()
            .Include(z => z.Rule)
            .Include(z => z.Tariffs)
            .SingleOrDefaultAsync(z => z.Id == command.ZoneId && z.IsActive && z.Rule != null, ct);

        if (zone is null)
        {
            return new Error(ErrorType.NotFound, "zone_not_found", "The parking zone does not exist.");
        }

        // The price is always calculated here. The driver's price only tells us whether they saw the right one.
        var now = clock.GetUtcNow().UtcDateTime;
        var pricing = PriceCalculator.Calculate(zone, now, command.Minutes);
        if (pricing.Error is { } pricingError)
        {
            return pricingError.ToError(zone.Rule!);
        }

        var quote = pricing.Quote!;
        if (quote.Amount != command.ExpectedAmount)
        {
            return new Error(ErrorType.Conflict, "price_changed",
                $"The price is now {quote.Amount:0.00} {quote.Currency}. Confirm the new price.");
        }

        await expiry.CloseForVehicle(command.VehicleId, ct);

        var order = CreateSessionWithOrder(userId, command.VehicleId, zone, quote, idempotencyKey!, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey())
        {
            db.ChangeTracker.Clear();

            // The same request arrived twice at the same moment (a double click), and the other one was saved first.
            if (await payments.Repeat(idempotencyKey!, userId, sessionId: null, ct) is { } saved)
            {
                return saved;
            }

            if (exception.IsDuplicateKey("IX_parking_sessions_open_vehicle_key"))
            {
                return new Error(ErrorType.Conflict, "vehicle_has_open_session",
                    "This vehicle already has an active parking session or a payment in progress.");
            }

            throw;
        }

        logger.LogInformation("Order {MerchantOrderId} created for session {SessionId}", order.MerchantOrderId, order.SessionId);

        return await payments.RequestLink(order, ct);
    }

    private ParkingOrder CreateSessionWithOrder(
        Guid userId, Guid vehicleId, Zone zone, PriceQuote quote, string idempotencyKey, DateTime now)
    {
        var session = new ParkingSession
        {
            Id = Guid.CreateVersion7(now),
            UserId = userId,
            VehicleId = vehicleId,
            ZoneId = zone.Id,
            Status = SessionStatus.Pending,
            CreatedAt = now,
        };

        var order = ParkingOrder.Create(OrderType.New, session, zone, quote, idempotencyKey, now);

        db.ParkingOrders.Add(order);
        db.RecordCreation(session.Id, HistoryEntityType.Session, session.Id, session.Status, now);
        db.RecordCreation(session.Id, HistoryEntityType.Order, order.Id, order.Status, now);

        return order;
    }
}
