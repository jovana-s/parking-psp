using Parking.Domain;

namespace Parking.Api.Common;

public static class PricingErrors
{
    /// <summary>The message the driver sees when the zone rules do not allow the requested parking.</summary>
    public static Error ToError(this PricingError error, ZoneRule rule) => error switch
    {
        PricingError.DurationNotAllowed => new Error(ErrorType.Validation, "duration_not_allowed",
            $"Choose between {rule.MinMinutes} and {rule.MaxMinutes} minutes, in steps of {rule.StepMinutes}."),
        PricingError.OutsideBillingHours => new Error(ErrorType.Validation, "outside_billing_hours",
            $"Parking in this zone is free now. Billing hours are {rule.BillingStart:HH\\:mm}-{rule.BillingEnd:HH\\:mm}."),
        _ => throw new InvalidOperationException($"Unknown pricing error {error}."),
    };

    /// <summary>The message the driver sees when the session cannot be extended.</summary>
    public static Error ToError(this ExtensionError error, ZoneRule rule) => error switch
    {
        ExtensionError.SessionNotActive => new Error(ErrorType.Conflict, "session_not_active",
            "Only an active parking session can be extended."),
        ExtensionError.NotAllowedInZone => new Error(ErrorType.Conflict, "extension_not_allowed",
            "Parking cannot be extended in this zone."),
        ExtensionError.LimitReached => new Error(ErrorType.Conflict, "extension_limit_reached",
            $"Parking in this zone can be extended at most {rule.MaxExtensions} times."),
        ExtensionError.InProgress => new Error(ErrorType.Conflict, "extension_in_progress",
            "The payment of another extension of this session is in progress."),
        ExtensionError.NotNeeded => new Error(ErrorType.Conflict, "extension_not_needed",
            $"Parking is free after {rule.BillingEnd:HH\\:mm}, so there is nothing to extend."),
        _ => throw new InvalidOperationException($"Unknown extension error {error}."),
    };
}
