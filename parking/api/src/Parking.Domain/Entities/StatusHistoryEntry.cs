namespace Parking.Domain;

/// <summary>Append-only record of one status change of an order, session, extension or refund.</summary>
public class StatusHistoryEntry
{
    public long Id { get; set; }
    public Guid SessionId { get; set; }
    public HistoryEntityType EntityType { get; set; }
    /// <summary>ID of the order, session or extension that changed (the order ID for refunds).</summary>
    public Guid EntityId { get; set; }
    /// <summary>Null when the entity is created.</summary>
    public string? FromStatus { get; set; }
    public string ToStatus { get; set; } = string.Empty;
    public StatusChangeSource Source { get; set; }
    public string? Details { get; set; }
    public DateTime OccurredAt { get; set; }

    public ParkingSession Session { get; set; } = null!;
}
