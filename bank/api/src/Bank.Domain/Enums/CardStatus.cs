namespace Bank.Domain;

public enum CardStatus
{
    Active,
    /// <summary>E.g. reported as lost. Every payment with the card is declined.</summary>
    Blocked,
}
