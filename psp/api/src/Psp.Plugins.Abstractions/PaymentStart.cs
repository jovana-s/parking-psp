namespace Psp.Plugins.Abstractions;

public enum PaymentStartOutcome
{
    /// <summary>The payment is open and the customer goes to <see cref="PaymentStart.RedirectUrl"/>.</summary>
    Redirect,

    /// <summary>
    /// The payment service did not answer, so it is unknown whether the payment was opened. The transaction keeps
    /// waiting, and opening the payment can be repeated.
    /// </summary>
    Unavailable,

    /// <summary>The payment service refused for good, so nothing was or will be charged.</summary>
    Rejected,

    /// <summary>The payment service refused because the deadline has passed, so nothing was or will be charged.</summary>
    Expired,
}

/// <summary>Outcome of opening a payment in the payment service.</summary>
public sealed record PaymentStart
{
    private PaymentStart(PaymentStartOutcome outcome, Uri? redirectUrl = null, string? reason = null)
    {
        Outcome = outcome;
        RedirectUrl = redirectUrl;
        Reason = reason;
    }

    public PaymentStartOutcome Outcome { get; }

    /// <summary>Where the customer pays. Set only for <see cref="PaymentStartOutcome.Redirect"/>.</summary>
    public Uri? RedirectUrl { get; }

    /// <summary>Why the payment was refused, for the history of the transaction. Set only for <see cref="PaymentStartOutcome.Rejected"/>.</summary>
    public string? Reason { get; }

    public static PaymentStart Unavailable { get; } = new(PaymentStartOutcome.Unavailable);

    public static PaymentStart Expired { get; } = new(PaymentStartOutcome.Expired);

    public static PaymentStart RedirectTo(Uri url) => new(PaymentStartOutcome.Redirect, redirectUrl: url);

    public static PaymentStart Rejected(string reason) => new(PaymentStartOutcome.Rejected, reason: reason);
}
