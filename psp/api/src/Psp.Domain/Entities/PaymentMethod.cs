namespace Psp.Domain;

/// <summary>A payment method the PSP offers. Each one is handled by the plug-in with the same code.</summary>
public class PaymentMethod
{
    public Guid Id { get; set; }
    /// <summary>Code of the plug-in that handles the method, e.g. CARD or QR_IPS.</summary>
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    /// <summary>Switched off for all merchants at once, without a restart.</summary>
    public bool Enabled { get; set; }
}
