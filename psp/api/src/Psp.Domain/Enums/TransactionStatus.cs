namespace Psp.Domain;

/// <summary>Status of a PSP transaction. The allowed transitions are in <see cref="Transaction"/>.</summary>
public enum TransactionStatus
{
    /// <summary>Created by the merchant, no payment method chosen yet.</summary>
    Initiated,
    /// <summary>Payment method chosen and locked, waiting for the outcome from the payment service.</summary>
    AwaitingPayment,
    /// <summary>Paid. Can still be refunded.</summary>
    Success,
    /// <summary>Declined, nothing was charged. Final.</summary>
    Failed,
    /// <summary>Deadline passed and nothing was charged. Final.</summary>
    Expired,
    /// <summary>Technical error, nothing was charged. Final.</summary>
    Error,
    /// <summary>Refund requested, waiting for the payment service.</summary>
    RefundPending,
    /// <summary>Money returned. Final.</summary>
    Refunded,
}

public static class TransactionStatusExtensions
{
    /// <summary>A final status never changes again.</summary>
    public static bool IsFinal(this TransactionStatus status) => status is
        TransactionStatus.Failed or TransactionStatus.Expired or TransactionStatus.Error or TransactionStatus.Refunded;
}
