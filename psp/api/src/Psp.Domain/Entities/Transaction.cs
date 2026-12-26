namespace Psp.Domain;

/// <summary>
/// One payment that a merchant asked the PSP to collect. The status changes only through the methods below,
/// which allow only the transitions of the state machine and record every change in <see cref="Events"/>.
/// </summary>
/// <remarks>
/// <code>
/// INITIATED ──method chosen──► AWAITING_PAYMENT ──► SUCCESS ──► REFUND_PENDING ──► REFUNDED
///     │                              ├──► FAILED              ▲         │
///     └──deadline passed──► EXPIRED  ├──► ERROR               └─rejected┘
///                                    └──► EXPIRED (confirmed: nothing charged)
/// </code>
/// </remarks>
public sealed class Transaction
{
    public const decimal MaxAmount = 1_000_000m;

    private static readonly TimeSpan MinCheckWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxCheckWait = TimeSpan.FromHours(1);

    private readonly List<TransactionEvent> _events = [];

    // For EF Core.
    private Transaction()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The merchant that created the transaction. Every query is filtered by it.</summary>
    public Guid ClientId { get; private set; }

    /// <summary>The merchant's ID of the order. Unique per merchant, which makes initialization idempotent.</summary>
    public string MerchantOrderId { get; private set; } = string.Empty;

    /// <summary>Locked when the amount is signed by the merchant and never changes.</summary>
    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Signature of the amount and the other fields that never change. Set once, when the transaction is opened.</summary>
    public string AmountHmac { get; private set; } = string.Empty;

    public TransactionStatus Status { get; private set; }

    /// <summary>Null until the customer chooses a method, then locked.</summary>
    public Guid? PaymentMethodId { get; private set; }

    /// <summary>Random part of the payment page address. Unlike <see cref="Id"/>, it cannot be guessed.</summary>
    public string PaymentToken { get; private set; } = string.Empty;

    public DateTime MerchantTimestamp { get; private set; }

    /// <summary>Payment deadline set by the merchant. Nothing is charged after it.</summary>
    public DateTime ExpiresAt { get; private set; }

    /// <summary>ID of the outcome in the payment service. Null until the outcome is known.</summary>
    public string? GlobalTransactionId { get; private set; }

    /// <summary>Moment of payment as recorded by the payment service. Null until the outcome is known.</summary>
    public DateTime? AcquirerTimestamp { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime UpdatedAt { get; private set; }

    /// <summary>When the PSP itself looks at how the transaction ended, if nobody tells it before. Null once it has ended.</summary>
    public DateTime? NextCheckAt { get; private set; }

    /// <summary>Optimistic concurrency token: two parallel changes of the same transaction cannot both be saved.</summary>
    public int Version { get; private set; }

    /// <summary>Append-only history of status changes, oldest first.</summary>
    public IReadOnlyList<TransactionEvent> Events => _events;

    public static Transaction Create(
        Guid clientId,
        string merchantOrderId,
        decimal amount,
        string currency,
        DateTime merchantTimestamp,
        DateTime expiresAt,
        string paymentToken,
        DateTime now)
    {
        // The API validates the request first and returns a proper error. These checks only make sure
        // that an invalid transaction can never exist, whoever creates it.
        if (string.IsNullOrWhiteSpace(merchantOrderId))
        {
            throw new ArgumentException("The merchant order ID is required.", nameof(merchantOrderId));
        }

        if (amount <= 0 || amount > MaxAmount || decimal.Round(amount, 2) != amount)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "The amount must be positive, at most 1,000,000 and have at most two decimals.");
        }

        if (currency is not { Length: 3 } || !currency.All(char.IsAsciiLetterUpper))
        {
            throw new ArgumentException("The currency must be a three-letter ISO 4217 code in capital letters.", nameof(currency));
        }

        if (expiresAt <= now)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAt), expiresAt, "The deadline must be in the future.");
        }

        if (string.IsNullOrWhiteSpace(paymentToken))
        {
            throw new ArgumentException("The payment token is required.", nameof(paymentToken));
        }

        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            ClientId = clientId,
            MerchantOrderId = merchantOrderId,
            Amount = amount,
            Currency = currency,
            Status = TransactionStatus.Initiated,
            PaymentToken = paymentToken,
            MerchantTimestamp = merchantTimestamp,
            ExpiresAt = expiresAt,
            CreatedAt = now,
            UpdatedAt = now,
            // Without a chosen method there is nothing to ask before the deadline.
            NextCheckAt = expiresAt,
        };
        transaction.Record(null, TransactionStatus.Initiated, TransactionEventSource.Merchant, null, now);
        return transaction;
    }

    /// <summary>Stores the signature computed by the PSP. The domain has no keys, so it only makes sure it is set once.</summary>
    public void SetAmountHmac(string amountHmac)
    {
        if (AmountHmac.Length > 0)
        {
            throw new InvalidOperationException("The amount is already signed.");
        }

        AmountHmac = amountHmac;
    }

    public bool IsPastDeadline(DateTime now) => now >= ExpiresAt;

    /// <summary>
    /// Every minute until the deadline, when most payments end. After it only an unavailable payment service can keep the
    /// transaction waiting, so the waits grow: each is as long as the time since the deadline, at most an hour.
    /// </summary>
    public void ScheduleNextCheck(DateTime now)
    {
        var wait = now - ExpiresAt;
        NextCheckAt = now + (wait < MinCheckWait ? MinCheckWait : wait > MaxCheckWait ? MaxCheckWait : wait);
    }

    /// <summary>
    /// Locks the payment method chosen by the customer. Choosing the same method again (e.g. the customer
    /// reopens the link) changes nothing, so it leads to the same payment and never to a second one.
    /// </summary>
    public TransitionResult ChoosePaymentMethod(Guid paymentMethodId, DateTime now)
    {
        if (Status == TransactionStatus.AwaitingPayment && PaymentMethodId == paymentMethodId)
        {
            return TransitionResult.Unchanged;
        }

        if (Status != TransactionStatus.Initiated || IsPastDeadline(now))
        {
            return TransitionResult.Rejected;
        }

        PaymentMethodId = paymentMethodId;
        return MoveTo(TransactionStatus.AwaitingPayment, TransactionEventSource.Customer, $"Payment method {paymentMethodId} chosen.", now);
    }

    /// <summary>The payment service confirmed that the funds were reserved.</summary>
    public TransitionResult MarkSucceeded(string globalTransactionId, DateTime acquirerTimestamp, TransactionEventSource source, DateTime now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(globalTransactionId);

        // A late duplicate of the same outcome, also after a refund has started.
        if (Status is TransactionStatus.Success or TransactionStatus.RefundPending or TransactionStatus.Refunded)
        {
            return GlobalTransactionId == globalTransactionId ? TransitionResult.Unchanged : TransitionResult.Rejected;
        }

        if (Status != TransactionStatus.AwaitingPayment)
        {
            return TransitionResult.Rejected;
        }

        GlobalTransactionId = globalTransactionId;
        AcquirerTimestamp = acquirerTimestamp;
        return MoveTo(TransactionStatus.Success, source, null, now);
    }

    /// <summary>The payment service declined the payment. A declined payment also has an outcome ID.</summary>
    public TransitionResult MarkFailed(string? globalTransactionId, DateTime? acquirerTimestamp, string reason, TransactionEventSource source, DateTime now)
    {
        if (Status == TransactionStatus.Failed)
        {
            return GlobalTransactionId == globalTransactionId ? TransitionResult.Unchanged : TransitionResult.Rejected;
        }

        if (Status != TransactionStatus.AwaitingPayment)
        {
            return TransitionResult.Rejected;
        }

        GlobalTransactionId = globalTransactionId;
        AcquirerTimestamp = acquirerTimestamp;
        return MoveTo(TransactionStatus.Failed, source, reason, now);
    }

    /// <summary>A technical error that guarantees nothing was charged (e.g. the bank rejected the initialization).</summary>
    public TransitionResult MarkError(string reason, TransactionEventSource source, DateTime now)
    {
        if (Status == TransactionStatus.Error)
        {
            return TransitionResult.Unchanged;
        }

        return Status == TransactionStatus.AwaitingPayment
            ? MoveTo(TransactionStatus.Error, source, reason, now)
            : TransitionResult.Rejected;
    }

    /// <summary>
    /// Ends a transaction in which nothing was charged before the deadline. Without a chosen method the PSP
    /// decides alone once the deadline has passed. With a chosen method only the payment service can confirm
    /// it (status EXPIRED, or an unknown payment after the deadline), so the caller must have that confirmation.
    /// </summary>
    public TransitionResult Expire(TransactionEventSource source, DateTime now)
    {
        return Status switch
        {
            TransactionStatus.Expired => TransitionResult.Unchanged,
            TransactionStatus.Initiated when IsPastDeadline(now) => MoveTo(TransactionStatus.Expired, source, "Deadline passed without a chosen payment method.", now),
            TransactionStatus.AwaitingPayment => MoveTo(TransactionStatus.Expired, source, "The payment service confirmed that nothing was charged.", now),
            _ => TransitionResult.Rejected,
        };
    }

    /// <summary>The merchant asked for the money to be returned. Only a paid transaction can be refunded.</summary>
    public TransitionResult RequestRefund(string reason, DateTime now)
    {
        if (Status == TransactionStatus.RefundPending)
        {
            return TransitionResult.Unchanged;
        }

        return Status == TransactionStatus.Success
            ? MoveTo(TransactionStatus.RefundPending, TransactionEventSource.Merchant, reason, now)
            : TransitionResult.Rejected;
    }

    /// <summary>The payment service returned the money.</summary>
    public TransitionResult CompleteRefund(TransactionEventSource source, DateTime now)
    {
        if (Status == TransactionStatus.Refunded)
        {
            return TransitionResult.Unchanged;
        }

        return Status == TransactionStatus.RefundPending
            ? MoveTo(TransactionStatus.Refunded, source, null, now)
            : TransitionResult.Rejected;
    }

    /// <summary>The payment service refused the refund. The transaction is paid again and a new attempt is possible.</summary>
    public TransitionResult RejectRefund(string reason, TransactionEventSource source, DateTime now)
    {
        return Status == TransactionStatus.RefundPending
            ? MoveTo(TransactionStatus.Success, source, reason, now)
            : TransitionResult.Rejected;
    }

    private TransitionResult MoveTo(TransactionStatus to, TransactionEventSource source, string? details, DateTime now)
    {
        var from = Status;
        Status = to;
        UpdatedAt = now;
        if (to == TransactionStatus.AwaitingPayment)
        {
            ScheduleNextCheck(now);
        }
        else
        {
            NextCheckAt = null;
        }

        Record(from, to, source, details, now);
        return TransitionResult.Applied;
    }

    private void Record(TransactionStatus? from, TransactionStatus to, TransactionEventSource source, string? details, DateTime now) =>
        _events.Add(new TransactionEvent(Id, from, to, source, details, now));
}
