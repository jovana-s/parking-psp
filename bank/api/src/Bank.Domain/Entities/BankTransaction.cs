namespace Bank.Domain;

/// <summary>The outcome of a payment request: one per request, written once, for approved and declined payments.</summary>
public sealed class BankTransaction
{
    // For EF Core.
    private BankTransaction()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Public ID of the outcome, sent to the PSP and the merchant.</summary>
    public Guid GlobalTransactionId { get; private set; }

    public Guid PaymentRequestId { get; private set; }

    /// <summary>Null when the card is unknown.</summary>
    public Guid? PayerAccountId { get; private set; }

    /// <summary>Null when the card is unknown.</summary>
    public Guid? CardId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public BankTransactionStatus Status { get; private set; }

    /// <summary>Null when approved.</summary>
    public DeclineReason? DeclineReason { get; private set; }

    /// <summary>When the bank decided. For an approved payment this is when the parking starts.</summary>
    public DateTime AcquirerTimestamp { get; private set; }

    /// <param name="declineReason">Null when the payment is approved.</param>
    public static BankTransaction Create(PaymentRequest payment, Card? card, DeclineReason? declineReason, DateTime now)
    {
        if (declineReason is null && card is null)
        {
            throw new ArgumentException("A payment cannot be approved without a card.", nameof(card));
        }

        return new BankTransaction
        {
            Id = Guid.CreateVersion7(now),
            GlobalTransactionId = Guid.NewGuid(),
            PaymentRequestId = payment.Id,
            PayerAccountId = card?.AccountId,
            CardId = card?.Id,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Status = declineReason is null ? BankTransactionStatus.Approved : BankTransactionStatus.Declined,
            DeclineReason = declineReason,
            AcquirerTimestamp = now,
        };
    }
}
