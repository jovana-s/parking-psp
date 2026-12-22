using Psp.Plugins.Abstractions;

namespace Psp.Plugins.Card;

/// <summary>
/// Payment by card on the bank's page. Card data is entered only there: neither this plug-in nor the PSP ever sees it.
/// </summary>
public sealed class CardPaymentPlugin : IPaymentMethodPlugin
{
    private static readonly string[] Currencies = ["RSD", "EUR"];

    public string Code => "CARD";

    public bool Supports(string currency) => Currencies.Contains(currency);

    // The bank is not connected yet, so the payment cannot be opened.
    public Task<PaymentStart> Start(PaymentContext context, CancellationToken ct) => Task.FromResult(PaymentStart.Unavailable);
}
