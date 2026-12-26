using System.Data;
using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;

namespace Psp.Api.Features.StatusChecks;

/// <summary>Which transactions have to be checked now: those whose next_check_at has come.</summary>
public sealed class DueTransactions(PspDbContext db, TimeProvider clock)
{
    private const int BatchSize = 50;

    /// <summary>
    /// Takes the next transactions, so that no other PSP instance checks them at the same time. SKIP LOCKED: rows that another
    /// instance is just taking are skipped instead of waited for.
    /// </summary>
    /// <returns>Their IDs, at most <see cref="BatchSize"/>. Empty when nothing more is due.</returns>
    public async Task<IReadOnlyList<Guid>> Take(CancellationToken ct)
    {
        // READ COMMITTED locks only the rows it returns, not the gaps between them, so new transactions can be added meanwhile.
        await using var dbTransaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var due = await db.Transactions
            .FromSql($"""
                SELECT * FROM transactions
                WHERE next_check_at <= {now}
                ORDER BY next_check_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        // Moved before the check: if this instance stops in the middle of it, the transaction is simply due again later.
        due.ForEach(t => t.ScheduleNextCheck(now));
        await db.SaveChangesAsync(ct);
        await dbTransaction.CommitAsync(ct);
        return due.ConvertAll(t => t.Id);
    }
}
