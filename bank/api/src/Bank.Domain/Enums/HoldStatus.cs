namespace Bank.Domain;

public enum HoldStatus
{
    Active,
    /// <summary>The money was given back to the customer (refund).</summary>
    Released,
}
