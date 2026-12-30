using System.Data;
using Microsoft.EntityFrameworkCore;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Sessions;

/// <summary>
/// Writes EXPIRED for active sessions whose time has run out. Drivers see the right status even before that, but until it is
/// written the session still holds the vehicle, which can have only one open session.
/// Special case 7: a session whose extension is still being paid stays open, because the payment may yet prolong it.
/// </summary>
public sealed class SessionExpiry(ParkingDbContext db, TimeProvider clock)
{
    private const int BatchSize = 100;

    /// <summary>Closes one batch. Sessions that someone else is changing right now are left for the next round.</summary>
    /// <returns>True when the batch was full, so there may be more.</returns>
    public async Task<bool> CloseBatch(CancellationToken ct)
    {
        var now = Now();
        return await Close(db.ParkingSessions.FromSql(
            $"""
            SELECT * FROM parking_sessions s
            WHERE status = 'ACTIVE' AND ends_at <= {now}
              AND NOT EXISTS (SELECT 1 FROM session_extensions e WHERE e.pending_session_key = s.id)
            ORDER BY ends_at LIMIT {BatchSize}
            FOR UPDATE SKIP LOCKED
            """),
            now, ct) == BatchSize;
    }

    /// <summary>Closes the vehicle's expired session, if there is one, so the driver does not wait for the background job.</summary>
    public Task CloseForVehicle(Guid vehicleId, CancellationToken ct)
    {
        var now = Now();
        return Close(db.ParkingSessions.FromSql(
            $"SELECT * FROM parking_sessions WHERE open_vehicle_key = {vehicleId} AND status = 'ACTIVE' AND ends_at <= {now} FOR UPDATE"),
            now, ct);
    }

    private async Task<int> Close(IQueryable<ParkingSession> lockedSessions, DateTime now, CancellationToken ct)
    {
        // READ COMMITTED locks only the rows that were found, not the gaps between them, so payments that activate other
        // sessions at the same time do not wait.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var sessions = await lockedSessions.ToListAsync(ct);

        // Asked again now that the sessions are locked: an extension may have been saved just before that.
        var ids = sessions.ConvertAll(s => s.Id);
        var beingExtended = await db.SessionExtensions
            .Where(e => e.PendingSessionKey != null && ids.Contains(e.SessionId))
            .Select(e => e.SessionId)
            .ToListAsync(ct);

        foreach (var session in sessions.Where(s => !beingExtended.Contains(s.Id)))
        {
            session.Expire(now);
            db.StatusHistory.Add(new StatusHistoryEntry
            {
                SessionId = session.Id,
                EntityType = HistoryEntityType.Session,
                EntityId = session.Id,
                FromStatus = UpperSnakeEnumConverter<SessionStatus>.ToText(SessionStatus.Active),
                ToStatus = UpperSnakeEnumConverter<SessionStatus>.ToText(session.Status),
                Source = StatusChangeSource.System,
                OccurredAt = now,
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return sessions.Count;
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
