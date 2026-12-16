namespace Parking.Domain;

/// <summary>Webhook events received from the PSP (processed idempotently by EventId).</summary>
public class InboxEvent
{
    public Guid Id { get; set; }
    public string EventId { get; set; } = string.Empty;
    public string MerchantOrderId { get; set; } = string.Empty;
    public string PspTransactionId { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public DateTime ReceivedAt { get; set; }
    public DateTime? ProcessedAt { get; set; }
}
