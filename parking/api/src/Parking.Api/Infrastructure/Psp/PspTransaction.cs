namespace Parking.Api.Infrastructure.Psp;

/// <summary>
/// The transaction as the PSP describes it (the transaction object of the contract). It is the same in the webhook and in the
/// answer to a status check.
/// </summary>
public sealed record PspTransaction(
    string? TransactionId,
    string? MerchantOrderId,
    string? Status,
    decimal? Amount,
    string? Currency,
    string? GlobalTransactionId,
    DateTimeOffset? AcquirerTimestamp);
