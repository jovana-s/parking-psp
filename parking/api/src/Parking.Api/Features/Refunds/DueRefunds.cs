using System.Data;
using Microsoft.EntityFrameworkCore;
using Parking.Api.Infrastructure.Persistence;

namespace Parking.Api.Features.Refunds;

/// <summary>Which refunds have to be sent, or asked about, now: those that have not ended and whose next_check_at has come.</summary>
public sealed class DueRefunds(ParkingDbContext db, TimeProvider clock)
{
    private const int BatchSize = 20;

    /// <summary>Takes the next refunds. Orders that someone else is changing right now are left for the next round.</summary>
    /// <returns>The IDs of their orders, at most <see cref="BatchSize"/>. Empty when nothing more is due.</returns>
    public async Task<IReadOnlyList<Guid>> Take(CancellationToken ct)
    {
        // READ COMMITTED locks only the rows it returns, not the gaps between them, so new orders can be added meanwhile.
        await using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        // Only a paid order can have a refund; the condition is here because of the index on status and next_check_at.
        var due = await db.ParkingOrders
            .FromSql($"""
                SELECT * FROM parking_orders
                WHERE status = 'PAID' AND next_check_at <= {now} AND refund_status = 'REQUESTED'
                ORDER BY next_check_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        // Moved before the request: if the application stops in the middle of it, the refund is simply due again later.
        due.ForEach(o => o.ScheduleNextRefundCheck(now));
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
        return due.ConvertAll(o => o.Id);
    }
}
