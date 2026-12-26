namespace Psp.Plugins.Abstractions;

/// <summary>What the payment service answered when it was asked how a payment ended.</summary>
public sealed record PaymentStatusResult
{
    private PaymentStatusResult(bool isFinal, PaymentOutcome? outcome = null)
    {
        IsFinal = isFinal;
        Outcome = outcome;
    }

    /// <summary>False while the customer can still pay, or while it is not certain that nothing will be charged.</summary>
    public bool IsFinal { get; }

    /// <summary>The decision about the payment. Null when it is not final, and when it ended without a decision.</summary>
    public PaymentOutcome? Outcome { get; }

    /// <summary>Not decided yet. The core asks again later.</summary>
    public static PaymentStatusResult Pending { get; } = new(isFinal: false);

    /// <summary>The deadline passed without a payment: nothing was charged and nothing can be charged any more.</summary>
    public static PaymentStatusResult NotCharged { get; } = new(isFinal: true);

    /// <summary>The payment was approved or declined.</summary>
    public static PaymentStatusResult Decided(PaymentOutcome outcome) => new(isFinal: true, outcome);
}
