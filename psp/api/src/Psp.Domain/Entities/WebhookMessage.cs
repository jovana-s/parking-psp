namespace Psp.Domain;

/// <summary>
/// A message for the merchant about a new transaction status. Saved in the same database transaction as the status, so
/// there is never a changed status without a message; a background job sends it until the merchant confirms it.
/// </summary>
public sealed class WebhookMessage
{
    /// <summary>
    /// How long a claimed message belongs to the PSP instance that is sending it. If that instance stops in the meantime,
    /// the message is due again after this. Must be longer than the wait for the merchant's answer.
    /// </summary>
    public static readonly TimeSpan ClaimDuration = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromHours(24);

    /// <summary>The waits after the first failed attempts; after them the message is sent every hour.</summary>
    private static readonly TimeSpan[] FirstWaits =
        [TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15)];

    // For EF Core.
    private WebhookMessage()
    {
    }

    /// <param name="id">Also the event ID in the payload: a repeated message has the same one, so the merchant can ignore it.</param>
    public WebhookMessage(Guid id, Guid transactionId, Guid clientId, string payload, DateTime now)
    {
        Id = id;
        TransactionId = transactionId;
        ClientId = clientId;
        Payload = payload;
        Status = WebhookStatus.Pending;
        NextAttemptAt = now;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid TransactionId { get; private set; }

    public Guid ClientId { get; private set; }

    /// <summary>The exact JSON body, the same in every attempt. Describes the transaction as it was when the status changed.</summary>
    public string Payload { get; private set; } = string.Empty;

    public WebhookStatus Status { get; private set; }

    public int Attempts { get; private set; }

    public DateTime NextAttemptAt { get; private set; }

    public DateTime CreatedAt { get; private set; }

    public DateTime? DeliveredAt { get; private set; }

    /// <summary>Starts an attempt. Until the claim ends, no other instance takes the message.</summary>
    public void Claim(DateTime now)
    {
        Attempts++;
        NextAttemptAt = now + ClaimDuration;
    }

    public void MarkDelivered(DateTime now)
    {
        Status = WebhookStatus.Delivered;
        DeliveredAt = now;
    }

    public void MarkAttemptFailed(DateTime now)
    {
        if (now - CreatedAt >= GiveUpAfter)
        {
            Status = WebhookStatus.Failed;
            return;
        }

        NextAttemptAt = now + (Attempts <= FirstWaits.Length ? FirstWaits[Attempts - 1] : TimeSpan.FromHours(1));
    }
}
