using Microsoft.EntityFrameworkCore;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Sessions;

public sealed record SessionResponse(
    Guid Id,
    string Plate,
    string ZoneCode,
    string ZoneName,
    SessionStatus Status,
    DateTime? StartsAt,
    DateTime? EndsAt,
    int ExtensionsCount,
    List<OrderResponse> Orders);

public sealed record OrderResponse(
    OrderType Type,
    decimal Amount,
    string Currency,
    int Minutes,
    OrderStatus Status,
    RefundStatus RefundStatus,
    DateTime CreatedAt,
    DateTime? PaidAt);

/// <summary>The driver's sessions, newest first, each with its orders: the first purchase and every extension.</summary>
public sealed class GetSessionsHandler(ParkingDbContext db, TimeProvider clock)
{
    public async Task<List<SessionResponse>> Handle(Guid userId, CancellationToken ct)
    {
        var sessions = await db.ParkingSessions
            .AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .Select(s => new
            {
                Session = s,
                s.Vehicle.Plate,
                ZoneCode = s.Zone.Code,
                ZoneName = s.Zone.Name,
                Orders = s.Orders
                    .OrderBy(o => o.CreatedAt)
                    .Select(o => new OrderResponse(o.OrderType, o.Amount, o.Currency, o.DurationMinutes, o.Status, o.RefundStatus, o.CreatedAt, o.PaidAt))
                    .ToList(),
            })
            .ToListAsync(ct);

        var now = clock.GetUtcNow().UtcDateTime;

        return sessions
            .Select(x => new SessionResponse(
                x.Session.Id, x.Plate, x.ZoneCode, x.ZoneName, x.Session.EffectiveStatus(now),
                x.Session.StartsAt, x.Session.EndsAt, x.Session.ExtensionsCount, x.Orders))
            .ToList();
    }
}
