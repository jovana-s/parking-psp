using System.Globalization;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;

namespace Psp.Api.Features.Transactions;

/// <summary>
/// A transaction as the merchant sees it, exactly as in the contract. The webhook and the status check use the same one, so
/// the merchant can process both in the same way.
/// </summary>
/// <param name="PaymentMethod">Null until the customer chooses one.</param>
/// <param name="GlobalTransactionId">Null until the payment service decides, like <paramref name="AcquirerTimestamp"/>.</param>
/// <param name="Refund">Always null for now: there are no refunds yet.</param>
public sealed record TransactionDetails(
    Guid TransactionId,
    string MerchantOrderId,
    string Status,
    decimal Amount,
    string Currency,
    string? PaymentMethod,
    string? GlobalTransactionId,
    string? AcquirerTimestamp,
    string ExpiresAt,
    object? Refund)
{
    public static TransactionDetails From(Transaction transaction, string? paymentMethodCode) => new(
        transaction.Id,
        transaction.MerchantOrderId,
        UpperSnakeEnumConverter<TransactionStatus>.ToText(transaction.Status),
        transaction.Amount,
        transaction.Currency,
        paymentMethodCode,
        transaction.GlobalTransactionId,
        transaction.AcquirerTimestamp is { } time ? ToContractTime(time) : null,
        ToContractTime(transaction.ExpiresAt),
        Refund: null);

    /// <summary>The contract's format: UTC with milliseconds, e.g. 2026-12-18T13:30:00.123Z.</summary>
    public static string ToContractTime(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
}
