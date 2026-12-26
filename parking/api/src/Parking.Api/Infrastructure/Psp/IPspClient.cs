namespace Parking.Api.Infrastructure.Psp;

/// <summary>What the parking system sends to the PSP to start a payment.</summary>
/// <param name="MerchantOrderId">Unique per order. Also sent as the Idempotency-Key, so a repeated request returns the same payment.</param>
/// <param name="ExpiresAtUtc">Payment deadline: the PSP and the bank do not charge after it.</param>
public sealed record PaymentRequest(
    string MerchantOrderId,
    decimal Amount,
    string Currency,
    DateTime MerchantTimestampUtc,
    DateTime ExpiresAtUtc);

/// <param name="TransactionId">The PSP's ID of the transaction.</param>
/// <param name="PaymentUrl">The page where the driver chooses the payment method.</param>
public sealed record PspPayment(string TransactionId, string PaymentUrl);

public interface IPspClient
{
    Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct);

    /// <summary>Asks how the payment of an order stands.</summary>
    /// <returns>Null when the PSP does not know the order, e.g. because the request to start the payment never arrived.</returns>
    Task<PspTransaction?> GetTransaction(string merchantOrderId, CancellationToken ct);
}
