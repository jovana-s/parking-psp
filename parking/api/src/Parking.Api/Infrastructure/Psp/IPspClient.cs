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

/// <summary>What the parking system sends to the PSP to give the money of a paid order back.</summary>
/// <param name="IdempotencyKey">The same in every attempt, so the money is never returned twice.</param>
public sealed record RefundRequest(string MerchantOrderId, decimal Amount, string Currency, string IdempotencyKey);

public interface IPspClient
{
    Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct);

    /// <summary>Asks how the payment of an order stands.</summary>
    /// <returns>Null when the PSP does not know the order, e.g. because the request to start the payment never arrived.</returns>
    Task<PspTransaction?> GetTransaction(string merchantOrderId, CancellationToken ct);

    /// <summary>Asks for a refund. The same request sent again starts nothing new and tells how the refund stands.</summary>
    /// <returns>FAILED also when the PSP refused the request itself for good.</returns>
    Task<PspRefund> RequestRefund(RefundRequest request, CancellationToken ct);
}
