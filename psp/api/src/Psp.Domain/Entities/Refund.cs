namespace Psp.Domain;

/// <summary>
/// A merchant's request to give the money of a paid transaction back: always the whole amount. Saved before the payment
/// service is asked, so a refund is never forgotten; a background job sends it until there is an answer.
/// </summary>
public sealed class Refund
{
    private static readonly TimeSpan MinWait = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(1);

    // For EF Core.
    private Refund()
    {
    }

    /// <param name="idempotencyKey">Set by the merchant. The same key means the same refund, sent again because the answer was lost.</param>
    public Refund(Transaction transaction, Guid idempotencyKey, string reason, DateTime now)
    {
        Id = Guid.CreateVersion7(now);
        TransactionId = transaction.Id;
        IdempotencyKey = idempotencyKey;
        Amount = transaction.Amount;
        Currency = transaction.Currency;
        Reason = reason;
        Status = RefundStatus.Pending;
        RequestedAt = now;
        NextAttemptAt = now;
    }

    /// <summary>Also sent to the payment service as its idempotency key: however many times it is asked, it is one refund.</summary>
    public Guid Id { get; private set; }

    public Guid TransactionId { get; private set; }

    public Guid IdempotencyKey { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>Why the merchant returns the money, e.g. SERVICE_NOT_PROVIDED.</summary>
    public string Reason { get; private set; } = string.Empty;

    public RefundStatus Status { get; private set; }

    /// <summary>Why the payment service refused. Null unless the refund failed.</summary>
    public string? FailureReason { get; private set; }

    public DateTime RequestedAt { get; private set; }

    public DateTime? CompletedAt { get; private set; }

    /// <summary>When the payment service is asked next. Null once it has answered.</summary>
    public DateTime? NextAttemptAt { get; private set; }

    /// <summary>The waits grow while the payment service is unavailable: each is as long as the time since the request, at most an hour.</summary>
    public void ScheduleNextAttempt(DateTime now)
    {
        var wait = now - RequestedAt;
        NextAttemptAt = now + (wait < MinWait ? MinWait : wait > MaxWait ? MaxWait : wait);
    }

    public void Complete(DateTime now)
    {
        End(RefundStatus.Completed);
        CompletedAt = now;
    }

    public void Fail(string reason)
    {
        End(RefundStatus.Failed);
        FailureReason = reason;
    }

    private void End(RefundStatus status)
    {
        if (Status != RefundStatus.Pending)
        {
            throw new InvalidOperationException($"Refund {Id} is already {Status}.");
        }

        Status = status;
        NextAttemptAt = null;
    }
}
