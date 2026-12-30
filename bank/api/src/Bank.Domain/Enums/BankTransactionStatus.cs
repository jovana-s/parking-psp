namespace Bank.Domain;

/// <summary>Outcome of a payment. It never changes, except when an approved payment is refunded.</summary>
public enum BankTransactionStatus
{
    /// <summary>The money is reserved on the customer's account.</summary>
    Approved,
    /// <summary>Nothing was reserved.</summary>
    Declined,
    /// <summary>It was approved, and later the whole amount was given back to the customer.</summary>
    Refunded,
}
