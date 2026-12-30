using Psp.BankIntegration;
using Psp.Plugins.Abstractions;

namespace Psp.Plugins.Qr;

/// <summary>
/// Payment by scanning an IPS QR code on the bank's page with the customer's banking app. The bank makes the code and converts
/// the amount to RSD if needed.
/// </summary>
public sealed class QrPaymentPlugin(BankPayments bank) : IPaymentMethodPlugin
{
    private static readonly string[] Currencies = ["RSD", "EUR"];

    public string Code => "QR_IPS";

    public bool Supports(string currency) => Currencies.Contains(currency);

    public Task<PaymentStart> Start(PaymentContext context, CancellationToken ct) => bank.Open(context, "QR", ct);

    public Task<PaymentStatusResult> GetStatus(PaymentContext context, CancellationToken ct) => bank.GetStatus(context, ct);

    public Task<RefundResult> Refund(PaymentContext context, RefundRequest refund, CancellationToken ct) => bank.Refund(context, refund, ct);
}
