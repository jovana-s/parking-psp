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

    /// <summary>
    /// Starts the paid parking. The time runs from the moment of payment, not from the click or the confirmation. If the
    /// confirmation came so late that the paid time has already passed, the session is cancelled instead.
    /// </summary>
    /// <returns>False when the parking could not be given, so the money must be returned.</returns>
    public bool StartPaidParking(DateTime paidAt, int minutes, DateTime nowUtc)
    {
        EnsurePending();
        var endsAt = paidAt.AddMinutes(minutes);
        if (endsAt <= nowUtc)
        {
            Status = SessionStatus.Cancelled;
            return false;
        }

        Status = SessionStatus.Active;
        StartsAt = paidAt;
        EndsAt = endsAt;
        return true;
    }

    /// <summary>The payment did not succeed, so the parking never starts and the vehicle can be parked again.</summary>
    public void CancelUnpaid()
    {
        EnsurePending();
        Status = SessionStatus.Cancelled;
    }

    /// <summary>
    /// Special case 7: gives the added time of a paid extension, or rejects it. The moment of payment decides, not the moment
    /// of the confirmation: parking may have run out in the meantime. The time is added to the original end, so there is no gap.
    /// </summary>
    /// <param name="zone">Loaded with its rules, which may have changed during the payment.</param>
    /// <returns>Null when the session is extended. Otherwise it is unchanged and the money must be returned.</returns>
    public ExtensionRejection? ExtendPaid(SessionExtension extension, ParkingOrder order, Zone zone, DateTime nowUtc)
    {
        if (Status != SessionStatus.Active || EndsAt is not { } endsAt || order.PaidAt is not { } paidAt)
        {
            throw new InvalidOperationException($"Session {Id} is {Status}, so extension {extension.Id} cannot be applied.");
        }

        var newEndsAt = endsAt.AddMinutes(extension.AddedMinutes);
        ExtensionRejection? rejection =
            order.IsTooLateToPay(paidAt) ? ExtensionRejection.PaidTooLate
            : newEndsAt <= nowUtc ? ExtensionRejection.ConfirmedTooLate
            : !ExtensionCalculator.IsAllowed(zone, ExtensionsCount, extension.AddedMinutes) ? ExtensionRejection.NoLongerAllowed
            : null;

        if (rejection is not null)
        {
            extension.Reject(nowUtc);
            return rejection;
        }

        EndsAt = newEndsAt;
        ExtensionsCount++;
        extension.Apply(newEndsAt, nowUtc);
        return null;
    }

    /// <summary>The paid time has run out, so the vehicle can be parked again.</summary>
    public void Expire(DateTime nowUtc)
    {
        if (EffectiveStatus(nowUtc) != SessionStatus.Expired || Status == SessionStatus.Expired)
        {
            throw new InvalidOperationException($"Session {Id} is {Status} until {EndsAt:O}, so it cannot expire.");
        }

        Status = SessionStatus.Expired;
    }

    private void EnsurePending()
    {
        if (Status != SessionStatus.Pending)
        {
            throw new InvalidOperationException($"Session {Id} is {Status}, but only a pending session waits for its payment.");
        }
    }
}
