namespace Parking.Api.Domain;

public class SessionExtension
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public Guid OrderId { get; set; }
    public int AddedMinutes { get; set; }
    public DateTime EndsAtBefore { get; set; }
    public DateTime? EndsAtAfter { get; set; }
    public ExtensionStatus Status { get; set; }
    public DateTime InitiatedAt { get; set; }
    public DateTime? ResolvedAt { get; set; }
    /// <summary>Generated column: the session ID while the extension is PENDING. It is unique, so a session can have at most one pending extension.</summary>
    public Guid? PendingSessionKey { get; private set; }

    public ParkingSession Session { get; set; } = null!;
    public ParkingOrder Order { get; set; } = null!;
}
