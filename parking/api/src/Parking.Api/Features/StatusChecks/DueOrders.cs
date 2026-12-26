using System.Data;
using Microsoft.EntityFrameworkCore;
using Parking.Api.Infrastructure.Persistence;

namespace Parking.Api.Features.StatusChecks;

/// <summary>Which orders have to be checked now: those that wait for their payment and whose next_check_at has come.</summary>
public sealed class DueOrders(ParkingDbContext db, TimeProvider clock)
{
    private const int BatchSize = 50;

    /// <summary>Takes the next orders. Orders that someone else is changing right now are left for the next round.</summary>
    /// <returns>Their IDs, at most <see cref="BatchSize"/>. Empty when nothing more is due.</returns>
    public async Task<IReadOnlyList<Guid>> Take(CancellationToken ct)
    {
        // READ COMMITTED locks only the rows it returns, not the gaps between them, so new orders can be added meanwhile.
        await using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.ParkingOrders
            .FromSql($"""
                SELECT * FROM parking_orders
                WHERE status = 'PENDING_PAYMENT' AND next_check_at <= {now}
                ORDER BY next_check_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        // Moved before the check: if the application stops in the middle of it, the order is simply due again later.
        due.ForEach(o => o.ScheduleNextCheck(now));
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
        return due.ConvertAll(o => o.Id);
    }
}
