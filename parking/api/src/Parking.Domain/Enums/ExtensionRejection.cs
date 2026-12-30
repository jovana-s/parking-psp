namespace Parking.Domain;

/// <summary>Why an extension that was paid cannot be given, so the money must be returned.</summary>
public enum ExtensionRejection
{
    /// <summary>The bank charged after the payment deadline.</summary>
    PaidTooLate,
    /// <summary>The confirmation came when the extended time had already passed.</summary>
    ConfirmedTooLate,
    /// <summary>The zone rules changed during the payment.</summary>
    NoLongerAllowed,
}
