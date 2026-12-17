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
}
