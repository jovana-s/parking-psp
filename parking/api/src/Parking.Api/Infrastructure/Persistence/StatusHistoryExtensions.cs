using Parking.Domain;

namespace Parking.Api.Infrastructure.Persistence;

public static class StatusHistoryExtensions
{
    /// <summary>Adds the first status of something the driver has just created. The caller saves it.</summary>
    public static void RecordCreation<TStatus>(
        this ParkingDbContext db, Guid sessionId, HistoryEntityType type, Guid entityId, TStatus status, DateTime now)
        where TStatus : struct, Enum =>
        db.StatusHistory.Add(new StatusHistoryEntry
        {
            SessionId = sessionId,
            EntityType = type,
            EntityId = entityId,
            ToStatus = UpperSnakeEnumConverter<TStatus>.ToText(status),
            Source = StatusChangeSource.User,
            OccurredAt = now,
        });

    /// <summary>Adds one status change to the history. The caller saves it together with the change itself.</summary>
    public static void RecordChange<TStatus>(
        this ParkingDbContext db, Guid sessionId, HistoryEntityType type, Guid entityId, TStatus from, TStatus to,
        StatusChangeSource source, string? details, DateTime now)
        where TStatus : struct, Enum =>
        db.StatusHistory.Add(new StatusHistoryEntry
        {
            SessionId = sessionId,
            EntityType = type,
            EntityId = entityId,
            FromStatus = UpperSnakeEnumConverter<TStatus>.ToText(from),
            ToStatus = UpperSnakeEnumConverter<TStatus>.ToText(to),
            Source = source,
            Details = details,
            OccurredAt = now,
        });
}
