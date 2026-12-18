namespace Psp.Domain;

/// <summary>
/// Append-only record of one status change of a transaction: what changed, why, and what caused it.
/// Records are only added, never changed or deleted, so the whole path of every payment can be reconstructed.
/// </summary>
public sealed class TransactionEvent
{
    // For EF Core.
    private TransactionEvent()
    {
    }

    internal TransactionEvent(
        Guid transactionId,
        TransactionStatus? fromStatus,
        TransactionStatus toStatus,
        TransactionEventSource source,
        string? details,
        DateTime occurredAt)
    {
        TransactionId = transactionId;
        FromStatus = fromStatus;
        ToStatus = toStatus;
        Source = source;
        Details = details;
        OccurredAt = occurredAt;
    }

    public long Id { get; private set; }

    public Guid TransactionId { get; private set; }

    /// <summary>Null when the transaction is created.</summary>
    public TransactionStatus? FromStatus { get; private set; }

    public TransactionStatus ToStatus { get; private set; }

    public TransactionEventSource Source { get; private set; }

    /// <summary>Reason or context, e.g. the decline reason. Never contains card data.</summary>
    public string? Details { get; private set; }

    public DateTime OccurredAt { get; private set; }
}
