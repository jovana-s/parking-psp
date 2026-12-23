namespace Bank.Domain;

public enum MerchantStatus
{
    Active,
    /// <summary>No new payments can be opened for the merchant.</summary>
    Suspended,
}
