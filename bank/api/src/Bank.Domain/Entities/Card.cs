namespace Bank.Domain;

/// <summary>
/// A payment card of a customer's account. The card number is stored only encrypted and as a keyed hash.
/// The CVV is not here on purpose: it is never stored, but computed again when a payment is checked.
/// </summary>
public class Card
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public string PanEncrypted { get; set; } = string.Empty;
    /// <summary>Finds the card by its number without decrypting all the others.</summary>
    public string PanHash { get; set; } = string.Empty;
    /// <summary>The only part of the number that may be shown.</summary>
    public string Last4 { get; set; } = string.Empty;
    public string HolderName { get; set; } = string.Empty;
    public int ExpiryMonth { get; set; }
    public int ExpiryYear { get; set; }
    public CardBrand Brand { get; set; }
    public CardStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }

    public Account Account { get; set; } = null!;
}
