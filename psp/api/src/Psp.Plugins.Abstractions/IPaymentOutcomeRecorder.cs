namespace Psp.Plugins.Abstractions;

/// <summary>
/// Implemented by the PSP core. A plug-in that learns how a payment ended (e.g. from the bank's callback) reports it here;
/// only the core changes the transaction. The plug-in must have verified that the message really came from its payment service.
/// </summary>
public interface IPaymentOutcomeRecorder
{
    /// <summary>Safe to repeat: the same outcome reported again changes nothing and is accepted.</summary>
    Task<OutcomeReceipt> Record(PaymentOutcome outcome, CancellationToken ct);
}

/// <param name="IsPaid">True when the money was reserved, false when the payment was declined.</param>
/// <param name="GlobalTransactionId">The payment service's ID of the outcome.</param>
/// <param name="AcquirerTimestamp">When the payment service decided (UTC).</param>
/// <param name="Amount">What the payment service charged or declined, compared with the transaction.</param>
/// <param name="DeclineReason">Null when paid. Never contains card data.</param>
public sealed record PaymentOutcome(
    Guid TransactionId,
    bool IsPaid,
    string GlobalTransactionId,
    DateTime AcquirerTimestamp,
    decimal Amount,
    string Currency,
    string? DeclineReason);

public enum OutcomeReceipt
{
    /// <summary>Saved now, or already known.</summary>
    Accepted,

    /// <summary>The amount or currency is not the one of the transaction. Nothing was changed.</summary>
    AmountMismatch,

    /// <summary>The transaction already ended differently. Nothing was changed.</summary>
    Conflict,
}
