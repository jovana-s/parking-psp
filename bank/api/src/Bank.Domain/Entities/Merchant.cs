namespace Bank.Domain;

/// <summary>A company that receives payments on its account in the bank, through a PSP.</summary>
public class Merchant
{
    public Guid Id { get; set; }
    /// <summary>Public ID issued by the bank, e.g. BANK-MERCH-001. Never the same as the merchant's ID in the PSP.</summary>
    public string MerchantId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public MerchantStatus Status { get; set; }
    /// <summary>The only PSP that may open payments for the merchant.</summary>
    public Guid PspClientId { get; set; }
    /// <summary>Where the money goes.</summary>
    public Guid AccountId { get; set; }
    public DateTime CreatedAt { get; set; }

    public PspClient PspClient { get; set; } = null!;
    public Account Account { get; set; } = null!;
}
