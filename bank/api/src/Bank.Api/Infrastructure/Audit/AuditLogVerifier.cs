using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Infrastructure.Audit;

/// <param name="Problem">Null when nobody changed the log.</param>
public sealed record AuditLogCheck(long EntryCount, string? Problem);

/// <summary>Reads the whole audit log and checks that no line was changed, removed or inserted.</summary>
public sealed class AuditLogVerifier(BankDbContext db, AuditLogHasher hasher)
{
    public async Task<AuditLogCheck> Verify(CancellationToken ct)
    {
        // Read first: lines added during the check are not a problem, they are only not checked.
        var head = await db.AuditLogHeads.AsNoTracking().SingleAsync(ct);

        var count = 0L;
        var previousHash = string.Empty;
        await foreach (var entry in db.AuditLog.AsNoTracking().Where(e => e.Id <= head.LastEntryId).OrderBy(e => e.Id).AsAsyncEnumerable().WithCancellation(ct))
        {
            if (entry.Id != count + 1)
            {
                return new AuditLogCheck(count, $"Entry {count + 1} is missing.");
            }

            if (!hasher.IsUnchanged(entry))
            {
                return new AuditLogCheck(count, $"Entry {entry.Id} was changed.");
            }

            if (entry.PreviousHash != previousHash)
            {
                return new AuditLogCheck(count, $"Entry {entry.Id} does not continue entry {count}.");
            }

            count++;
            previousHash = entry.Hash;
        }

        return count == head.LastEntryId && previousHash == head.LastHash
            ? new AuditLogCheck(count, null)
            : new AuditLogCheck(count, $"The log ends at entry {count}, but entry {head.LastEntryId} was the last one written.");
    }
}

public static class AuditLogExtensions
{
    public static IServiceCollection AddAuditLog(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<AuditLogHasher>();
        services.AddScoped<AuditLog>();
        services.AddScoped<AuditLogVerifier>();
        return services;
    }
}
