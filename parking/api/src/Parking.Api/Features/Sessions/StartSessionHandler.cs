using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Domain;

namespace Parking.Api.Features.Sessions;

/// <param name="ExpectedAmount">The price the driver saw. Only compared with the server's price, never charged.</param>
public sealed record StartSessionCommand(Guid ZoneId, Guid VehicleId, int Minutes, decimal ExpectedAmount);

public sealed record StartSessionResponse(
    Guid SessionId,
    decimal Amount,
    string Currency,
    int Minutes,
    string PaymentUrl,
    DateTime PaymentDeadline);

/// <summary>
/// Starts parking: saves a PENDING session with its first order and asks the PSP for a payment link.
/// The session becomes ACTIVE only when the PSP confirms the payment.
/// </summary>
public sealed class StartSessionHandler(
    ParkingDbContext db, IPspClient psp, SessionExpiry expiry, TimeProvider clock, ILogger<StartSessionHandler> logger)
{
    private const int MaxIdempotencyKeyLength = 64;

    public async Task<Result<StartSessionResponse>> Handle(
        Guid userId, string? idempotencyKey, StartSessionCommand command, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > MaxIdempotencyKeyLength)
        {
            return new Error(ErrorType.Validation, "idempotency_key_invalid",
                $"The Idempotency-Key header is required (at most {MaxIdempotencyKeyLength} characters).");
        }

        // A repeated request (e.g. a double click) gets the order that already exists.
        if (await FindOrder(idempotencyKey, ct) is { } existing)
        {
            return await Resume(existing, userId, ct);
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

        var order = CreateSessionWithOrder(userId, command.VehicleId, zone, quote, idempotencyKey, now);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey())
        {
            db.ChangeTracker.Clear();

            // The same request arrived twice at the same moment (a double click), and the other one was saved first.
            if (await FindOrder(idempotencyKey, ct) is { } saved)
            {
                return await Resume(saved, userId, ct);
            }

            if (exception.IsDuplicateKey("IX_parking_sessions_open_vehicle_key"))
            {
                return new Error(ErrorType.Conflict, "vehicle_has_open_session",
                    "This vehicle already has an active parking session or a payment in progress.");
            }

            throw;
        }

        logger.LogInformation("Order {MerchantOrderId} created for session {SessionId}", order.MerchantOrderId, order.SessionId);

        return await RequestPayment(order, ct);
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

        var order = new ParkingOrder
        {
            Id = Guid.CreateVersion7(now),
            MerchantOrderId = Guid.NewGuid().ToString("N"),
            Session = session,
            OrderType = OrderType.New,
            Amount = quote.Amount,
            Currency = quote.Currency,
            DurationMinutes = quote.Minutes,
            Status = OrderStatus.PendingPayment,
            IdempotencyKey = idempotencyKey,
            ExpiresAt = PaymentDeadline.Calculate(zone, now),
            RefundStatus = RefundStatus.None,
            CreatedAt = now,
        };

        // If no webhook comes, the background job asks the PSP.
        order.ScheduleNextCheck(now);

        db.ParkingOrders.Add(order);
        session.StatusHistory.Add(Created(HistoryEntityType.Session, session.Id, SessionStatus.Pending, now));
        session.StatusHistory.Add(Created(HistoryEntityType.Order, order.Id, OrderStatus.PendingPayment, now));

        return order;
    }

    private static StatusHistoryEntry Created<TStatus>(HistoryEntityType type, Guid id, TStatus status, DateTime now)
        where TStatus : struct, Enum => new()
    {
        EntityType = type,
        EntityId = id,
        ToStatus = UpperSnakeEnumConverter<TStatus>.ToText(status),
        Source = StatusChangeSource.User,
        OccurredAt = now,
    };

    private Task<ParkingOrder?> FindOrder(string idempotencyKey, CancellationToken ct) =>
        db.ParkingOrders.Include(o => o.Session).SingleOrDefaultAsync(o => o.IdempotencyKey == idempotencyKey, ct);

    private async Task<Result<StartSessionResponse>> Resume(ParkingOrder order, Guid userId, CancellationToken ct)
    {
        if (order.Session.UserId != userId || order.OrderType != OrderType.New)
        {
            return new Error(ErrorType.Conflict, "idempotency_key_reused", "This Idempotency-Key was already used for another request.");
        }

        // Nothing was charged and this order can no longer be paid. The driver needs a new one, with a new key.
        if (order.Status is OrderStatus.Failed or OrderStatus.Expired)
        {
            return new Error(ErrorType.Conflict, "payment_ended", "This payment has already ended without success. Start a new one.");
        }

        // Without a link the PSP did not answer last time, so it is asked again.
        return order.PaymentUrl is null ? await RequestPayment(order, ct) : ToResponse(order);
    }

    private async Task<Result<StartSessionResponse>> RequestPayment(ParkingOrder order, CancellationToken ct)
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

    private static StartSessionResponse ToResponse(ParkingOrder order) =>
        new(order.SessionId, order.Amount, order.Currency, order.DurationMinutes, order.PaymentUrl!, order.ExpiresAt);
}
