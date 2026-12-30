using Parking.Domain;

namespace Parking.Api.Infrastructure.Psp;

/// <summary>
/// The transaction as the PSP describes it (the transaction object of the contract). It is the same in the webhook and in the
/// answer to a status check.
/// </summary>
/// <param name="Refund">The latest refund. Null when the parking system did not ask for one.</param>
public sealed record PspTransaction(
    string? TransactionId,
    string? MerchantOrderId,
    string? Status,
    decimal? Amount,
    string? Currency,
    string? GlobalTransactionId,
    DateTimeOffset? AcquirerTimestamp,
    PspRefund? Refund = null)
{
    /// <summary>Special case 1: false when the PSP describes another amount, currency or transaction than the order has.</summary>
    public bool IsAbout(ParkingOrder order) =>
        Amount == order.Amount && Currency == order.Currency
        && (order.PspTransactionId is null || TransactionId == order.PspTransactionId);
}

/// <param name="Status">PENDING, COMPLETED (the money was given back) or FAILED (it was not).</param>
public sealed record PspRefund(string? Status, string? FailureReason = null);
