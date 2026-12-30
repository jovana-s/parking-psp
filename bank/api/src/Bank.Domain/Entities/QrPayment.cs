namespace Bank.Domain;

/// <summary>
/// The QR code of one payment request. Everything is set when the payment is opened, so a later change of the exchange rate does
/// not change the amount.
/// </summary>
public sealed class QrPayment
{
    // For EF Core.
    private QrPayment()
    {
    }

    public Guid Id { get; private set; }

    public Guid PaymentRequestId { get; private set; }

    /// <summary>
    /// The RO tag, by which the bank finds the payment of a scanned code. Not a secret: a payment also needs a signed-in customer.
    /// </summary>
    public string Reference { get; private set; } = string.Empty;

    /// <summary>The text in the QR code (<see cref="IpsQrCode"/>).</summary>
    public string IpsText { get; private set; } = string.Empty;

    /// <summary>What the customer pays: the amount of the request, converted to RSD if needed.</summary>
    public decimal AmountRsd { get; private set; }

    /// <summary>Null when the payment request is already in RSD.</summary>
    public Guid? ExchangeRateId { get; private set; }

    /// <param name="rate">The rate to RSD. Null when the payment request is already in RSD.</param>
    /// <param name="referenceNumber">Random digits, different for every payment.</param>
    public static QrPayment Create(PaymentRequest payment, Merchant merchant, ExchangeRate? rate, string referenceNumber)
    {
        if (payment.PayMethod != PayMethod.Qr)
        {
            throw new ArgumentException($"Payment request {payment.Id} is not paid with a QR code.", nameof(payment));
        }

        if (payment.Currency != "RSD" && (rate?.BaseCurrency, rate?.QuoteCurrency) != (payment.Currency, "RSD"))
        {
            throw new ArgumentException($"The rate from {payment.Currency} to RSD is required.", nameof(rate));
        }

        var amountRsd = rate?.Convert(payment.Amount) ?? payment.Amount;
        var reference = PaymentReference.Create(referenceNumber);
        return new QrPayment
        {
            Id = Guid.CreateVersion7(payment.CreatedAt),
            PaymentRequestId = payment.Id,
            Reference = reference,
            IpsText = IpsQrCode.Create(merchant.Account.AccountNumber, merchant.Name, amountRsd, reference).ToText(),
            AmountRsd = amountRsd,
            ExchangeRateId = rate?.Id,
        };
    }
}
