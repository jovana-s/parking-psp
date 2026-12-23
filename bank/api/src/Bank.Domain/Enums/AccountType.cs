namespace Bank.Domain;

public enum AccountType
{
    /// <summary>Pays, e.g. a driver's account.</summary>
    Customer,
    /// <summary>Receives payments, e.g. the parking system's account.</summary>
    Merchant,
}
