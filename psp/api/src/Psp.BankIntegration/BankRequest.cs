namespace Psp.BankIntegration;

/// <summary>
/// The one payment a transaction has in the bank. Saved before the bank is called: if the answer is lost, the PSP can
/// ask for the same payment again with the same merchant ID, STAN and timestamp (special case 2).
/// </summary>
public sealed class BankRequest
{
    /// <summary>The PSP transaction, also the primary key: a transaction can never have two payments in the bank.</summary>
    public Guid TransactionId { get; init; }

    /// <summary>The merchant's ID in the bank, not the one it uses with the PSP.</summary>
    public required string BankMerchantId { get; init; }

    /// <summary>System Trace Audit Number: six digits, unique only together with the merchant ID and the timestamp.</summary>
    public required string Stan { get; init; }

    /// <summary>When the request was created (UTC, whole milliseconds as in the contract, because it is part of the key).</summary>
    public DateTime PspTimestamp { get; init; }

    /// <summary>The bank's ID of the payment. Null until the bank answers.</summary>
    public string? PaymentId { get; set; }

    /// <summary>The bank's page where the customer pays. Null until the bank answers.</summary>
    public string? PaymentUrl { get; set; }
}

/// <summary>A single row that counts the issued STANs, shared by all instances of the PSP.</summary>
public sealed class StanCounter
{
    public int Id { get; init; }

    public long Issued { get; init; }
}
