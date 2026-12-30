namespace Psp.Plugins.Abstractions;

/// <summary>
/// One way to pay (card, QR code...). The PSP core keeps the transaction and its status; the plug-in only talks to its
/// own payment service. A new way to pay is a new project that implements this interface, and the core stays the same.
/// </summary>
public interface IPaymentMethodPlugin
{
    /// <summary>The code of the payment method this plug-in handles, e.g. "CARD" (payment_methods.code).</summary>
    string Code { get; }

    /// <param name="currency">A three-letter ISO 4217 code, e.g. "RSD".</param>
    bool Supports(string currency);

    /// <summary>
    /// Opens the payment in the payment service and tells where to send the customer. It is called again for the same
    /// transaction after a double click or a lost response, and must then lead to the same payment, never to a second one.
    /// </summary>
    Task<PaymentStart> Start(PaymentContext context, CancellationToken ct);

    /// <summary>
    /// Asks the payment service how the payment ended. Throws when there is no usable answer: then it is unknown how the
    /// payment ended, and the core asks again later.
    /// </summary>
    Task<PaymentStatusResult> GetStatus(PaymentContext context, CancellationToken ct);

    /// <summary>
    /// Gives the money of a successful payment back. Throws when there is no usable answer: then the core sends the same refund
    /// again later, and it must never return the money twice.
    /// </summary>
    Task<RefundResult> Refund(PaymentContext context, RefundRequest refund, CancellationToken ct);
}
