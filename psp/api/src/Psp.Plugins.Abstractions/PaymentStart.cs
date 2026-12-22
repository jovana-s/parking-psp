namespace Psp.Plugins.Abstractions;

/// <summary>Outcome of opening a payment in the payment service.</summary>
public sealed record PaymentStart
{
    private PaymentStart(Uri? redirectUrl) => RedirectUrl = redirectUrl;

    /// <summary>Where the customer pays. Null when the payment service did not answer.</summary>
    public Uri? RedirectUrl { get; }

    public static PaymentStart RedirectTo(Uri url) => new(url);

    /// <summary>
    /// The payment service did not answer, so it is unknown whether the payment was opened. The transaction keeps
    /// waiting, and opening the payment can be repeated.
    /// </summary>
    public static PaymentStart Unavailable { get; } = new((Uri?)null);
}
