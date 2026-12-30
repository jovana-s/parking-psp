namespace Bank.Domain;

/// <summary>A bank account, of a customer who pays or of a merchant who is paid.</summary>
public class Account
{
    public Guid Id { get; set; }
    /// <summary>18 digits: bank (3), account (13) and control number (2).</summary>
    public string AccountNumber { get; set; } = string.Empty;
    public string Currency { get; set; } = string.Empty;
    public AccountType AccountType { get; set; }
    /// <summary>Who signs in to the mobile app and pays from the account. Null for a merchant, or if the owner does not use the app.</summary>
    public Guid? CustomerId { get; set; }
    public decimal Balance { get; set; }
    /// <summary>The part of the balance reserved by approved payments. The rest can be spent.</summary>
    public decimal Reserved { get; set; }
    public DateTime CreatedAt { get; set; }
}
