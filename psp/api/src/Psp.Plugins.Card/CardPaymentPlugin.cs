using Psp.BankIntegration;
using Psp.Plugins.Abstractions;

namespace Psp.Plugins.Card;

/// <summary>
/// Payment by card on the bank's page. Card data is entered only there: neither this plug-in nor the PSP ever sees it.
/// </summary>
public sealed class CardPaymentPlugin(BankPayments bank) : IPaymentMethodPlugin
{
    private static readonly string[] Currencies = ["RSD", "EUR"];

    public string Code => "CARD";

    public bool Supports(string currency) => Currencies.Contains(currency);

    public Task<PaymentStart> Start(PaymentContext context, CancellationToken ct) => bank.Open(context, "CARD", ct);

    public Task<PaymentStatusResult> GetStatus(PaymentContext context, CancellationToken ct) => bank.GetStatus(context, ct);

    public Task<RefundResult> Refund(PaymentContext context, RefundRequest refund, CancellationToken ct) => bank.Refund(context, refund, ct);
}
