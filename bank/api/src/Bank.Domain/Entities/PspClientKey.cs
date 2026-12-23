namespace Bank.Domain;

/// <summary>
/// A key the PSP signs its requests with. A PSP can have two active keys at the same time,
/// so a key can be replaced without downtime.
/// </summary>
public class PspClientKey
{
    public Guid Id { get; set; }
    public Guid PspClientId { get; set; }
    /// <summary>Sent in the X-Key-Id header. Identifies the key, and through it the PSP.</summary>
    public string KeyId { get; set; } = string.Empty;
    /// <summary>Encrypted secret. Encrypted rather than hashed, because the bank needs it to verify signatures.</summary>
    public string SecretEncrypted { get; set; } = string.Empty;
    public PspKeyStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }

    public PspClient PspClient { get; set; } = null!;
}
