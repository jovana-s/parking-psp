namespace Bank.Domain;

/// <summary>The outcome of a payment request: one per request, for approved and declined payments. Only a refund changes it.</summary>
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

    /// <summary>Null for a QR code, or when the card is unknown.</summary>
    public Guid? CardId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public BankTransactionStatus Status { get; private set; }

    /// <summary>Null when approved.</summary>
    public DeclineReason? DeclineReason { get; private set; }

    /// <summary>When the bank decided. For an approved payment this is when the parking starts.</summary>
    public DateTime AcquirerTimestamp { get; private set; }

    /// <param name="payerAccountId">Null only for a declined payment with an unknown card.</param>
    /// <param name="cardId">Null for a QR code, or when the card is unknown.</param>
    /// <param name="declineReason">Null when the payment is approved.</param>
    public static BankTransaction Create(
        PaymentRequest payment, Guid? payerAccountId, Guid? cardId, DeclineReason? declineReason, DateTime now)
    {
        if (declineReason is null && payerAccountId is null)
        {
            throw new ArgumentException("A payment cannot be approved without an account to charge.", nameof(payerAccountId));
        }

        return new BankTransaction
        {
            Id = Guid.CreateVersion7(now),
            GlobalTransactionId = Guid.NewGuid(),
            PaymentRequestId = payment.Id,
            PayerAccountId = payerAccountId,
            CardId = cardId,
            Amount = payment.Amount,
            Currency = payment.Currency,
            Status = declineReason is null ? BankTransactionStatus.Approved : BankTransactionStatus.Declined,
            DeclineReason = declineReason,
            AcquirerTimestamp = now,
        };
    }

    /// <summary>
    /// Gives the whole amount back: the hold is released and the payment becomes REFUNDED. The caller also returns
    /// <see cref="Hold.Amount"/> to the account, in the same database transaction.
    /// </summary>
    public Refund Refund(Hold hold, Guid idempotencyKey, string reason, DateTime now)
    {
        if (Status != BankTransactionStatus.Approved)
        {
            throw new InvalidOperationException($"Bank transaction {Id} is {Status}, so it cannot be refunded.");
        }

        if (hold.BankTransactionId != Id || hold.Status != HoldStatus.Active)
        {
            throw new InvalidOperationException($"Hold {hold.Id} is {hold.Status} and does not hold the money of bank transaction {Id}.");
        }

        hold.Status = HoldStatus.Released;
        Status = BankTransactionStatus.Refunded;
        return Domain.Refund.Create(this, idempotencyKey, reason, now);
    }
}
