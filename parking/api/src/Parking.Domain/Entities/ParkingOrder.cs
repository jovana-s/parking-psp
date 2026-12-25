namespace Parking.Domain;

public class ParkingOrder
{
    public Guid Id { get; set; }
    public string MerchantOrderId { get; set; } = string.Empty;
    public Guid SessionId { get; set; }
    public OrderType OrderType { get; set; }
    /// <summary>Price snapshot taken when the order is created (sent to the PSP, never changes).</summary>
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "RSD";
    public int DurationMinutes { get; set; }
    public OrderStatus Status { get; set; }
    public string IdempotencyKey { get; set; } = string.Empty;
    public string? PspTransactionId { get; set; }
    /// <summary>PSP payment link, returned again when the driver repeats the same request.</summary>
    public string? PaymentUrl { get; set; }
    public string? GlobalTransactionId { get; set; }
    /// <summary>Payment deadline.</summary>
    public DateTime ExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }
    /// <summary>When to ask the PSP for the status next. Null when no check is needed.</summary>
    public DateTime? NextCheckAt { get; set; }
    public RefundStatus RefundStatus { get; set; }
    /// <summary>Set when a refund is requested. Repeated requests reuse it, a new attempt gets a new one.</summary>
    public string? RefundIdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }

    public ParkingSession Session { get; set; } = null!;
    public SessionExtension? Extension { get; set; }

    /// <summary>The payment is confirmed. Only an order that waits for its payment can change.</summary>
    /// <param name="paidAt">The moment of payment as recorded by the bank.</param>
    public void MarkPaid(string globalTransactionId, DateTime paidAt)
    {
        EnsurePendingPayment();
        Status = OrderStatus.Paid;
        GlobalTransactionId = globalTransactionId;
        PaidAt = paidAt;
        NextCheckAt = null;
    }

    /// <summary>The payment ended and nothing was charged.</summary>
    /// <param name="outcome">Failed or Expired.</param>
    public void MarkNotPaid(OrderStatus outcome, string? globalTransactionId)
    {
        EnsurePendingPayment();
        if (outcome is not (OrderStatus.Failed or OrderStatus.Expired))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), outcome, "The outcome must be Failed or Expired.");
        }

        Status = outcome;
        GlobalTransactionId = globalTransactionId;
        NextCheckAt = null;
    }

    /// <summary>The driver paid but did not get the parking. The order stays paid until the money is returned.</summary>
    public void RequestRefund(string idempotencyKey)
    {
        if (Status != OrderStatus.Paid || RefundStatus != RefundStatus.None)
        {
            throw new InvalidOperationException($"Order {Id} is {Status} with refund {RefundStatus}, so a refund cannot be requested.");
        }

        RefundStatus = RefundStatus.Requested;
        RefundIdempotencyKey = idempotencyKey;
    }

    private void EnsurePendingPayment()
    {
        if (Status != OrderStatus.PendingPayment)
        {
            throw new InvalidOperationException($"Order {Id} is already {Status}.");
        }
    }
}
