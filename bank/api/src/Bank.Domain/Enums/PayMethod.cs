namespace Bank.Domain;

/// <summary>What the bank shows to the customer.</summary>
public enum PayMethod
{
    /// <summary>A form for card data.</summary>
    Card,
    /// <summary>An IPS QR code, paid with the bank's mobile app.</summary>
    Qr,
}
