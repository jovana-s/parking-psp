using Parking.Api.Infrastructure.Psp;

namespace Parking.Api.Tests.Sessions;

/// <summary>Stands in for the PSP in handler tests: returns a payment link without charging anything.</summary>
public sealed class FakePspClient : IPspClient
{
    public Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct)
    {
        // The same order always gets the same transaction, as with the real PSP.
        var transactionId = $"fake-{request.MerchantOrderId}";
        return Task.FromResult(new PspPayment(transactionId, $"http://localhost:5102/pay/{transactionId}"));
    }

    public Task<PspTransaction?> GetTransaction(string merchantOrderId, CancellationToken ct) => throw new NotSupportedException();

    public Task<PspRefund> RequestRefund(RefundRequest request, CancellationToken ct) => throw new NotSupportedException();
}
