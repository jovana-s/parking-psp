using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Infrastructure.Audit;

/// <summary>Adds lines to the audit log (requirement 10 of PCI DSS).</summary>
public sealed class AuditLog(
    BankDbContext db, AuditLogHasher hasher, IHttpContextAccessor http, TimeProvider clock, ILogger<AuditLog> logger)
{
    /// <summary>
    /// Adds a line and saves it together with the caller's changes. Inside the caller's database transaction both are saved or
    /// neither: nothing is done without a trace. The end of the log stays locked until the commit, so this is the last step before it.
    /// </summary>
    public async Task Add(AuditAction action, string actor, string? target, bool succeeded, string? details, CancellationToken ct)
    {
        await using var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;

        // Not tracked, so that the values are always the ones from the database, read after the lock.
        var head = await db.AuditLogHeads
            .FromSql($"SELECT * FROM audit_log_head WHERE id = {AuditLogHead.SingleId} FOR UPDATE")
            .AsNoTracking()
            .SingleAsync(ct);

        var entry = new AuditLogEntry
        {
            Id = head.LastEntryId + 1,
            OccurredAt = clock.GetUtcNow().UtcDateTime.ToMilliseconds(),
            Actor = Shorten(actor, AuditLogEntry.MaxActorLength),
            Action = action,
            Target = target is null ? null : Shorten(target, AuditLogEntry.MaxTargetLength),
            Succeeded = succeeded,
            Origin = Shorten(http.HttpContext is { } context ? context.Connection.RemoteIpAddress?.ToString() ?? "unknown" : "console", AuditLogEntry.MaxOriginLength),
            Details = details is null ? null : Shorten(details, AuditLogEntry.MaxDetailsLength),
            PreviousHash = head.LastHash,
        };
        entry.Hash = hasher.Hash(entry);

        db.AuditLog.Add(entry);
        await db.SaveChangesAsync(ct);
        await db.AuditLogHeads.ExecuteUpdateAsync(set => set
            .SetProperty(h => h.LastEntryId, entry.Id)
            .SetProperty(h => h.LastHash, entry.Hash), ct);

        if (own is not null)
        {
            await own.CommitAsync(ct);
        }

        // A second copy outside the database: with it even a log rewritten by someone who has the key can be noticed.
        logger.LogInformation("Audit {Id}: {Actor} {Action} {Target}, succeeded: {Succeeded}, {Details} ({Hash})",
            entry.Id, entry.Actor, entry.Action, entry.Target, entry.Succeeded, entry.Details, entry.Hash);
    }

    // Some values come from requests that were not accepted, so they can be of any length and contain line breaks.
    private static string Shorten(string value, int maxLength)
    {
        var clean = string.Concat(value.Select(c => char.IsControl(c) || char.IsSurrogate(c) ? '?' : c));
        return clean.Length <= maxLength ? clean : clean[..maxLength];
    }
}
