namespace Bank.Domain;

/// <summary>Status of a request to collect a payment. Whether the money was reserved is in the bank transaction.</summary>
public enum PaymentRequestStatus
{
    /// <summary>Opened by the PSP, the customer has not paid yet.</summary>
    Created,
    /// <summary>The customer sent the payment data and the only attempt is used. The outcome is not known yet.</summary>
    InProgress,
    /// <summary>Processed and approved.</summary>
    Completed,
    /// <summary>Processed and declined, nothing was charged.</summary>
    Failed,
    /// <summary>Deadline passed without an attempt, nothing was charged.</summary>
    Expired,
}
