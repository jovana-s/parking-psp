namespace Parking.Domain;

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

    /// <summary>The added time is paid and given. Called by the session, which moves its end.</summary>
    internal void Apply(DateTime newEndsAt, DateTime nowUtc)
    {
        Resolve(ExtensionStatus.Applied, nowUtc);
        EndsAtAfter = newEndsAt;
    }

    /// <summary>Not paid, or paid but it cannot be given. The session keeps the time it had.</summary>
    public void Reject(DateTime nowUtc) => Resolve(ExtensionStatus.Rejected, nowUtc);

    /// <summary>The money of a paid but rejected extension was given back.</summary>
    public void MarkRefunded()
    {
        if (Status != ExtensionStatus.Rejected)
        {
            throw new InvalidOperationException($"Extension {Id} is {Status}, but only a rejected one is refunded.");
        }

        Status = ExtensionStatus.Refunded;
    }

    private void Resolve(ExtensionStatus status, DateTime nowUtc)
    {
        if (Status != ExtensionStatus.Pending)
        {
            throw new InvalidOperationException($"Extension {Id} is already {Status}.");
        }

        Status = status;
        ResolvedAt = nowUtc;
    }
}
