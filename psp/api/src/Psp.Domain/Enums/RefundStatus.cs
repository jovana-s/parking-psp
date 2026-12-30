namespace Psp.Domain;

public enum RefundStatus
{
    /// <summary>Accepted from the merchant. The payment service is asked until it answers.</summary>
    Pending,
    /// <summary>The money was given back.</summary>
    Completed,
    /// <summary>The payment service refused. The merchant can ask for a new refund.</summary>
    Failed,
}
