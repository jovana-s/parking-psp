namespace Bank.Domain;

public enum DeclineReason
{
    /// <summary>Unknown card, or a wrong CVV or expiry date. The answer does not say which.</summary>
    InvalidCardData,
    CardBlocked,
    InsufficientFunds,
    /// <summary>The account is in another currency than the payment.</summary>
    CurrencyNotSupported,
}
