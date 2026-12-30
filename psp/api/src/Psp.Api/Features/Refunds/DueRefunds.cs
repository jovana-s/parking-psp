using System.Data;
using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;

namespace Psp.Api.Features.Refunds;

/// <summary>Which refunds have to be sent now: those whose next_attempt_at has come.</summary>
public sealed class DueRefunds(PspDbContext db, TimeProvider clock)
{
    private const int BatchSize = 20;

    /// <summary>
    /// Takes the next refunds, so that no other PSP instance sends them at the same time. SKIP LOCKED: rows that another
    /// instance is just taking are skipped instead of waited for.
    /// </summary>
    /// <returns>Their IDs, at most <see cref="BatchSize"/>. Empty when nothing more is due.</returns>
    public async Task<IReadOnlyList<Guid>> Take(CancellationToken ct)
    {
        // READ COMMITTED locks only the rows it returns, not the gaps between them, so new refunds can be added meanwhile.
        await using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.Refunds
            .FromSql($"""
                SELECT * FROM refunds
                WHERE next_attempt_at <= {now}
                ORDER BY next_attempt_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        // Moved before the attempt: if this instance stops in the middle of it, the refund is simply due again later.
        due.ForEach(r => r.ScheduleNextAttempt(now));
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
        return due.ConvertAll(r => r.Id);
    }
}
