namespace Bank.Domain;

/// <summary>
/// Money given back for one approved payment: always the whole amount, at most once. Only refunds that were carried out are saved.
/// </summary>
public sealed class Refund
{
    // For EF Core.
    private Refund()
    {
    }

    public Guid Id { get; private set; }

    public Guid BankTransactionId { get; private set; }

    /// <summary>Set by the PSP. The same key means the same refund, sent again because the answer was lost.</summary>
    public Guid IdempotencyKey { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Why the merchant returned the money, e.g. SERVICE_NOT_PROVIDED.</summary>
    public string Reason { get; private set; } = string.Empty;

    public DateTime CompletedAt { get; private set; }

    internal static Refund Create(BankTransaction transaction, Guid idempotencyKey, string reason, DateTime now) => new()
    {
        Id = Guid.CreateVersion7(now),
        BankTransactionId = transaction.Id,
        IdempotencyKey = idempotencyKey,
        Amount = transaction.Amount,
        Currency = transaction.Currency,
        Reason = reason,
        CompletedAt = now,
    };
}
