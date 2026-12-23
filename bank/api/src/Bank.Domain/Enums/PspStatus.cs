namespace Bank.Domain;

public enum PspStatus
{
    Active,
    /// <summary>All requests of the PSP are rejected.</summary>
    Suspended,
}
