namespace Psp.Domain;

/// <summary>
/// A key the merchant signs its requests with. A merchant can have two active keys at the same time,
/// so a key can be replaced without downtime.
/// </summary>
public class ClientApiKey
{
    public Guid Id { get; set; }
    public Guid ClientId { get; set; }
    /// <summary>Sent in the X-Key-Id header. Identifies the key, and through it the merchant.</summary>
    public string KeyId { get; set; } = string.Empty;
    /// <summary>Encrypted secret. Encrypted rather than hashed, because the PSP needs it to verify signatures.</summary>
    public string SecretEncrypted { get; set; } = string.Empty;
    public ApiKeyStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }

    public Client Client { get; set; } = null!;
}
