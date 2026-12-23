using System.Text.Json;
using Psp.Plugins.Abstractions;

namespace Psp.BankIntegration;

/// <summary>Opens payments in the bank. Shared by all plug-ins that pay through the bank; they differ only in the payment method.</summary>
public sealed class BankPayments(BankRequestStore requests, BankClient bank)
{
    /// <param name="paymentMethod">"CARD" or "QR", as in the contract with the bank.</param>
    public async Task<PaymentStart> Open(PaymentContext payment, string paymentMethod, CancellationToken ct)
    {
        // Saved before the call: if the answer is lost, the next try sends the same STAN and timestamp.
        var request = await requests.GetOrCreate(payment.TransactionId, BankMerchantId(payment), ct);

        // The bank has already answered (a repeated click), so it is not asked again.
        if (request.PaymentUrl is not null)
        {
            return PaymentStart.RedirectTo(new Uri(request.PaymentUrl));
        }

        var answer = await bank.OpenPayment(request, payment, paymentMethod, ct);
        if (answer.RefusalCode is not null)
        {
            return answer.RefusalCode == "deadline_passed"
                ? PaymentStart.Expired
                : PaymentStart.Rejected($"The bank refused the payment: {answer.RefusalCode}.");
        }

        await requests.SaveAnswer(request, answer.PaymentId!, answer.PaymentUrl!, ct);
        return PaymentStart.RedirectTo(answer.PaymentUrl!);
    }

    private static string BankMerchantId(PaymentContext payment)
    {
        using var settings = JsonDocument.Parse(payment.MerchantSettings);
        return settings.RootElement.TryGetProperty("bankMerchantId", out var id) && id.GetString() is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException("The merchant's settings have no bankMerchantId.");
    }
}
