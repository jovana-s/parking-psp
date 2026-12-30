namespace Parking.Domain;

public class ParkingOrder
{
    private static readonly TimeSpan MinCheckWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MaxCheckWait = TimeSpan.FromHours(1);

    /// <summary>The clocks of the parking system and the PSP may differ a little.</summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(1);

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
    /// <summary>When to ask the PSP next how the payment, or later the refund, stands. Null when there is nothing to ask.</summary>
    public DateTime? NextCheckAt { get; set; }
    public RefundStatus RefundStatus { get; set; }
    /// <summary>Set when a refund is requested. Repeated requests reuse it, a new attempt gets a new one.</summary>
    public string? RefundIdempotencyKey { get; set; }
    public DateTime CreatedAt { get; set; }

    public ParkingSession Session { get; set; } = null!;
    public SessionExtension? Extension { get; set; }

    /// <summary>A new order that waits for its payment. The price is locked in it. If no webhook comes, the background job asks the PSP.</summary>
    public static ParkingOrder Create(
        OrderType type, ParkingSession session, Zone zone, PriceQuote quote, string idempotencyKey, DateTime now)
    {
        var order = new ParkingOrder
        {
            Id = Guid.CreateVersion7(now),
            MerchantOrderId = Guid.NewGuid().ToString("N"),
            SessionId = session.Id,
            Session = session,
            OrderType = type,
            Amount = quote.Amount,
            Currency = quote.Currency,
            DurationMinutes = quote.Minutes,
            Status = OrderStatus.PendingPayment,
            IdempotencyKey = idempotencyKey,
            ExpiresAt = PaymentDeadline.Calculate(zone, now),
            RefundStatus = RefundStatus.None,
            CreatedAt = now,
        };
        order.ScheduleNextCheck(now);
        return order;
    }

    /// <summary>The PSP opens no payment after the deadline, so an order it does not know by now will never be paid.</summary>
    public bool IsTooLateToPay(DateTime now) => now >= ExpiresAt + ClockTolerance;

    /// <summary>
    /// Every minute until the deadline, when most payments end. After it only an unavailable PSP can keep the order waiting,
    /// so the waits grow: each is as long as the time since the deadline, at most an hour.
    /// </summary>
    public void ScheduleNextCheck(DateTime now)
    {
        EnsurePendingPayment();
        var wait = now - ExpiresAt;
        NextCheckAt = now + (wait < MinCheckWait ? MinCheckWait : wait > MaxCheckWait ? MaxCheckWait : wait);
    }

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
    public void RequestRefund(string idempotencyKey, DateTime now)
    {
        if (Status != OrderStatus.Paid || RefundStatus != RefundStatus.None)
        {
            throw new InvalidOperationException($"Order {Id} is {Status} with refund {RefundStatus}, so a refund cannot be requested.");
        }

        RefundStatus = RefundStatus.Requested;
        RefundIdempotencyKey = idempotencyKey;
        NextCheckAt = now;
    }

    /// <summary>The PSP usually tells the outcome itself, within seconds. Refunds are rare, so asking every minute is not a burden.</summary>
    public void ScheduleNextRefundCheck(DateTime now)
    {
        EnsureRefundRequested();
        NextCheckAt = now + MinCheckWait;
    }

    /// <param name="isMoneyReturned">False when the refund was refused: the order is paid, and the driver has neither the parking nor the money.</param>
    public void EndRefund(bool isMoneyReturned)
    {
        EnsureRefundRequested();
        RefundStatus = isMoneyReturned ? RefundStatus.Completed : RefundStatus.Failed;
        NextCheckAt = null;
    }

    private void EnsureRefundRequested()
    {
        if (RefundStatus != RefundStatus.Requested)
        {
            throw new InvalidOperationException($"The refund of order {Id} is {RefundStatus}, not requested.");
        }
    }

    private void EnsurePendingPayment()
    {
        if (Status != OrderStatus.PendingPayment)
        {
            throw new InvalidOperationException($"Order {Id} is already {Status}.");
        }
    }
}
