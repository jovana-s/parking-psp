using Microsoft.EntityFrameworkCore;
using Parking.Domain;

namespace Parking.Api.Infrastructure.Persistence;

public static class OrderLoading
{
    /// <summary>Loads what an outcome of the order can change: its session and, if it bought more time, the extension with the zone rules.</summary>
    public static async Task LoadParking(this ParkingDbContext db, ParkingOrder order, CancellationToken ct)
    {
        await db.Entry(order).Reference(o => o.Session).LoadAsync(ct);
        if (order.OrderType == OrderType.Extension)
        {
            await db.Entry(order).Reference(o => o.Extension).LoadAsync(ct);
            await db.Entry(order.Session).Reference(s => s.Zone).Query().Include(z => z.Rule).LoadAsync(ct);
        }
    }
}
