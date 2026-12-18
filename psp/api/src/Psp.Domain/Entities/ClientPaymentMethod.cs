namespace Psp.Domain;

/// <summary>A merchant's subscription to one payment method.</summary>
public class ClientPaymentMethod
{
    public Guid ClientId { get; set; }
    public Guid PaymentMethodId { get; set; }
    /// <summary>Switched off for this merchant only. At least one method of a merchant always stays active.</summary>
    public bool Active { get; set; }
    /// <summary>
    /// Encrypted settings of the plug-in for this merchant, e.g. the merchant's ID in the bank. Their shape
    /// belongs to the plug-in, so a new payment method does not change this table.
    /// </summary>
    public string ConfigEncrypted { get; set; } = string.Empty;
    public DateTime SubscribedAt { get; set; }

    public Client Client { get; set; } = null!;
    public PaymentMethod PaymentMethod { get; set; } = null!;
}
