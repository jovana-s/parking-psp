namespace Parking.Domain;

public class ParkingSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid VehicleId { get; set; }
    public Guid ZoneId { get; set; }
    public SessionStatus Status { get; set; }
    /// <summary>Set only after the payment is confirmed.</summary>
    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public int ExtensionsCount { get; set; }
    /// <summary>Optimistic concurrency token: the DbContext increments it on every session update.</summary>
    public int Version { get; set; }
    /// <summary>Generated column: the vehicle ID while the session is PENDING or ACTIVE. It is unique, so a vehicle can have at most one open session.</summary>
    public Guid? OpenVehicleKey { get; private set; }
    public DateTime CreatedAt { get; set; }

    public User User { get; set; } = null!;
    public Vehicle Vehicle { get; set; } = null!;
    public Zone Zone { get; set; } = null!;
    public List<ParkingOrder> Orders { get; set; } = [];
    public List<SessionExtension> Extensions { get; set; } = [];
    public List<StatusHistoryEntry> StatusHistory { get; set; } = [];
    public ScheduledNotification? ScheduledNotification { get; set; }

    /// <summary>
    /// The status the driver sees. An active session expires the moment its time runs out, even before
    /// the background job writes EXPIRED.
    /// </summary>
    public SessionStatus EffectiveStatus(DateTime nowUtc) =>
        Status == SessionStatus.Active && EndsAt <= nowUtc ? SessionStatus.Expired : Status;
}
