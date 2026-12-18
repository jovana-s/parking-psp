namespace Psp.Domain;

/// <summary>A merchant (here the parking system) that uses the PSP to collect payments.</summary>
public class Client
{
    public Guid Id { get; set; }
    /// <summary>Public merchant ID issued by the PSP, e.g. PARKING-001. Never the same as the merchant's ID in the bank.</summary>
    public string MerchantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ClientStatus Status { get; set; }
    /// <summary>Where the customer returns after the payment. Registered once, never sent with a request.</summary>
    public string SuccessUrl { get; set; } = string.Empty;
    public string FailedUrl { get; set; } = string.Empty;
    public string ErrorUrl { get; set; } = string.Empty;
    /// <summary>Where status changes are sent. Registered once, never sent with a request.</summary>
    public string WebhookUrl { get; set; } = string.Empty;
    /// <summary>Encrypted secret the PSP signs webhooks with. Encrypted rather than hashed, because the PSP must use it.</summary>
    public string WebhookSecretEncrypted { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public List<ClientApiKey> ApiKeys { get; set; } = [];
    public List<ClientPaymentMethod> PaymentMethods { get; set; } = [];
}
