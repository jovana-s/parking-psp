using Parking.Api.Infrastructure.Psp;

namespace Parking.Api.Tests.Sessions;

/// <summary>Stands in for the PSP in handler tests: returns a payment link without charging anything.</summary>
public sealed class FakePspClient : IPspClient
{
    /// <summary>The answer to a status check. Without it, no status check is expected.</summary>
    public PspTransaction? Transaction { get; init; }

    /// <summary>The answer to a refund request. Without it, no refund is expected.</summary>
    public PspRefund? Refund { get; init; }

    public Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct)
    {
        // The same order always gets the same transaction, as with the real PSP.
        var transactionId = $"fake-{request.MerchantOrderId}";
        return Task.FromResult(new PspPayment(transactionId, $"http://localhost:5102/pay/{transactionId}"));
    }

    public Task<PspTransaction?> GetTransaction(string merchantOrderId, CancellationToken ct) =>
        Transaction is null ? throw new NotSupportedException() : Task.FromResult<PspTransaction?>(Transaction);

    public Task<PspRefund> RequestRefund(RefundRequest request, CancellationToken ct) =>
        Refund is null ? throw new NotSupportedException() : Task.FromResult(Refund);
}
