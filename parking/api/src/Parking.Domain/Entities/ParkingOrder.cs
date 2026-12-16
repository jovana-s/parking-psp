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
}
