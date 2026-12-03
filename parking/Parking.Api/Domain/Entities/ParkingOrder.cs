namespace Parking.Api.Domain;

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
    public string? GlobalTransactionId { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public RefundStatus RefundStatus { get; set; }
    public DateTime CreatedAt { get; set; }

    public ParkingSession Session { get; set; } = null!;
    public SessionExtension? Extension { get; set; }
}
