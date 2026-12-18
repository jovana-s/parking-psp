namespace Psp.Domain;

public enum ClientStatus
{
    Active,
    /// <summary>The merchant cannot start new transactions. Existing ones are still completed and reported.</summary>
    Suspended,
}
