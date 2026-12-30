using System.Text.Json;
using Psp.Plugins.Abstractions;

namespace Psp.BankIntegration;

/// <summary>Opens payments in the bank, asks how they ended and refunds them. Shared by all plug-ins that pay through the bank; they differ only in the payment method.</summary>
public sealed class BankPayments(BankRequestStore requests, BankClient bank, TimeProvider clock)
{
    /// <summary>Covers a small difference between the PSP's and the bank's clock.</summary>
    private static readonly TimeSpan ClockDifference = TimeSpan.FromMinutes(1);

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

    /// <exception cref="HttpRequestException">No usable answer, so it is unknown how the payment ended.</exception>
    public async Task<PaymentStatusResult> GetStatus(PaymentContext payment, CancellationToken ct)
    {
        var request = await requests.Find(payment.TransactionId, ct);
        var answer = request is null ? null : await bank.GetStatus(request, ct);

        return answer switch
        {
            // The bank does not know the payment: the request to open it was lost or never sent. The bank opens nothing after
            // the deadline, so then it is certain that nothing will be charged. Until then the customer can choose again.
            null => clock.GetUtcNow().UtcDateTime >= payment.ExpiresAt + ClockDifference ? PaymentStatusResult.NotCharged : PaymentStatusResult.Pending,
            { Status: "CREATED" or "IN_PROGRESS" } => PaymentStatusResult.Pending,
            { Status: "EXPIRED" } => PaymentStatusResult.NotCharged,
            {
                Status: "APPROVED" or "DECLINED", GlobalTransactionId: { Length: > 0 and <= 64 } globalTransactionId,
                AcquirerTimestamp: { } acquirerTimestamp, Amount: { } amount, Currency: { Length: 3 } currency,
            } => PaymentStatusResult.Decided(new PaymentOutcome(payment.TransactionId, answer.Status == "APPROVED", globalTransactionId,
                acquirerTimestamp.UtcDateTime, amount, currency, answer.DeclineReason)),
            _ => throw new HttpRequestException($"The bank answered with an unknown or incomplete status ({answer.Status})."),
        };
    }

    /// <exception cref="HttpRequestException">No usable answer, so it is unknown whether the money was given back.</exception>
    public async Task<RefundResult> Refund(PaymentContext payment, RefundRequest refund, CancellationToken ct) =>
        await bank.Refund(payment, refund, ct) is { } refusalCode
            ? RefundResult.Refused($"The bank refused the refund: {refusalCode}.")
            : RefundResult.Completed;

    private static string BankMerchantId(PaymentContext payment)
    {
        using var settings = JsonDocument.Parse(payment.MerchantSettings);
        return settings.RootElement.TryGetProperty("bankMerchantId", out var id) && id.GetString() is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException("The merchant's settings have no bankMerchantId.");
    }
}
