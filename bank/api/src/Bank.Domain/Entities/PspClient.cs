namespace Bank.Domain;

/// <summary>A PSP that has a contract with the bank and may open payments for its merchants.</summary>
public class PspClient
{
    public Guid Id { get; set; }
    /// <summary>Public ID issued by the bank, e.g. PSP-001.</summary>
    public string PspId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public PspStatus Status { get; set; }
    /// <summary>Where payment outcomes are sent. Registered once, never sent with a request.</summary>
    public string CallbackUrl { get; set; } = string.Empty;
    /// <summary>Where the customer returns after the payment. Registered once, never sent with a request.</summary>
    public string ReturnUrl { get; set; } = string.Empty;
    /// <summary>Encrypted secret the bank signs callbacks with. Encrypted rather than hashed, because the bank must use it.</summary>
    public string CallbackSecretEncrypted { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public List<PspClientKey> Keys { get; set; } = [];
}
