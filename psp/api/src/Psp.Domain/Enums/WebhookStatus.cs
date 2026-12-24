namespace Psp.Domain;

public enum WebhookStatus
{
    /// <summary>Waiting for its next attempt.</summary>
    Pending,
    /// <summary>The merchant confirmed it.</summary>
    Delivered,
    /// <summary>Given up after 24 hours. The merchant can still ask for the status.</summary>
    Failed,
}
