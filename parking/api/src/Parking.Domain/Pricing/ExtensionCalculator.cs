namespace Parking.Domain;

public enum ExtensionError
{
    SessionNotActive,
    NotAllowedInZone,
    LimitReached,
    /// <summary>Special case 6: the payment of another extension has not ended yet.</summary>
    InProgress,
    /// <summary>The session lasts until billing ends, so the driver can stay for free and has nothing to pay for.</summary>
    NotNeeded,
}

/// <summary>Either every extension the driver can buy, or the reason why the session cannot be extended.</summary>
public sealed record ExtensionResult(IReadOnlyList<PriceQuote> Quotes, ExtensionError? Error)
{
    public static implicit operator ExtensionResult(ExtensionError error) => new([], error);
}

/// <summary>
/// Decides whether a session can be extended and what each allowed duration costs. An extension continues where the paid
/// time ends, not at the moment of the click, so the driver neither loses time nor pays for it twice.
/// </summary>
public static class ExtensionCalculator
{
    /// <summary>Whether the zone still allows an extension that was already bought.</summary>
    public static bool IsAllowed(Zone zone, int extensionsCount, int minutes) =>
        zone is { IsActive: true, Rule: { ExtensionAllowed: true } rule }
        && extensionsCount < rule.MaxExtensions && minutes <= rule.MaxExtensionMinutes;

    /// <param name="session">Loaded with its extensions.</param>
    public static ExtensionResult Calculate(ParkingSession session, Zone zone, DateTime nowUtc)
    {
        var rule = zone.Rule ?? throw new InvalidOperationException($"Zone {zone.Code} has no rules.");

        if (session.EffectiveStatus(nowUtc) != SessionStatus.Active)
        {
            return ExtensionError.SessionNotActive;
        }

        if (!zone.IsActive || !rule.ExtensionAllowed)
        {
            return ExtensionError.NotAllowedInZone;
        }

        if (session.Extensions.Any(e => e.Status == ExtensionStatus.Pending))
        {
            return ExtensionError.InProgress;
        }

        if (session.ExtensionsCount >= rule.MaxExtensions)
        {
            return ExtensionError.LimitReached;
        }

        var endsAt = session.EndsAt!.Value;
        if (!PriceCalculator.IsBillingTime(zone, endsAt))
        {
            return ExtensionError.NotNeeded;
        }

        // The zone's minimum and maximum are for the first purchase. An extension has its own maximum.
        var quotes = new List<PriceQuote>();
        for (var minutes = rule.StepMinutes; minutes <= rule.MaxExtensionMinutes; minutes += rule.StepMinutes)
        {
            quotes.Add(PriceCalculator.Quote(zone, endsAt, minutes));
        }

        return new ExtensionResult(quotes, null);
    }
}
