namespace Bank.Domain;

/// <summary>
/// One payment that a PSP asked the bank to collect for a merchant. The amount, currency, payment method and
/// deadline are set when it is opened and never change.
/// </summary>
public sealed class PaymentRequest
{
    public const decimal MaxAmount = 1_000_000m;

    // For EF Core.
    private PaymentRequest()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>Random public ID, part of the payment page address. Unlike <see cref="Id"/>, it cannot be guessed.</summary>
    public string PaymentId { get; private set; } = string.Empty;

    /// <summary>The merchant that is paid (<see cref="Merchant.Id"/>, not the public merchant ID).</summary>
    public Guid MerchantRef { get; private set; }

    /// <summary>The PSP's number of the request. Repeats over time, so it is unique only with the merchant and the timestamp.</summary>
    public string Stan { get; private set; } = string.Empty;

    public DateTime PspTimestamp { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public PayMethod PayMethod { get; private set; }

    public PaymentRequestStatus Status { get; private set; }

    /// <summary>Payment deadline set by the merchant. Nothing is charged after it.</summary>
    public DateTime ExpiresAt { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public static PaymentRequest Create(
        string paymentId,
        Guid merchantRef,
        string stan,
        DateTime pspTimestamp,
        decimal amount,
        string currency,
        PayMethod payMethod,
        DateTime expiresAt,
        DateTime now)
    {
        // The API validates the request first and returns a proper error. These checks only make sure
        // that an invalid payment request can never exist, whoever creates it.
        if (string.IsNullOrWhiteSpace(paymentId))
        {
            throw new ArgumentException("The payment ID is required.", nameof(paymentId));
        }

        if (stan is not { Length: 6 } || !stan.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("The STAN must have exactly 6 digits.", nameof(stan));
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

        return new PaymentRequest
        {
            Id = Guid.NewGuid(),
            PaymentId = paymentId,
            MerchantRef = merchantRef,
            Stan = stan,
            PspTimestamp = pspTimestamp,
            Amount = amount,
            Currency = currency,
            PayMethod = payMethod,
            Status = PaymentRequestStatus.Created,
            ExpiresAt = expiresAt,
            CreatedAt = now,
        };
    }

    /// <summary>Whether the only attempt can still be made.</summary>
    public bool CanBePaid(DateTime now) => Status == PaymentRequestStatus.Created && now < ExpiresAt;

    /// <summary>Uses the only attempt. The outcome cannot be changed afterwards.</summary>
    public void Finish(bool approved, DateTime now)
    {
        if (!CanBePaid(now))
        {
            throw new InvalidOperationException($"A payment request with status {Status} and deadline {ExpiresAt:O} cannot be paid at {now:O}.");
        }

        Status = approved ? PaymentRequestStatus.Completed : PaymentRequestStatus.Failed;
    }

    /// <summary>Closes the request for good if the deadline passed and the only attempt was not used.</summary>
    /// <returns>True when the request has just expired.</returns>
    public bool ExpireIfUnpaid(DateTime now)
    {
        if (Status != PaymentRequestStatus.Created || now < ExpiresAt)
        {
            return false;
        }

        Status = PaymentRequestStatus.Expired;
        return true;
    }
}
