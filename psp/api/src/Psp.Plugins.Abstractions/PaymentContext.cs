namespace Psp.Plugins.Abstractions;

/// <summary>What a plug-in knows about the payment. The amount and currency are final.</summary>
/// <param name="ExpiresAt">Payment deadline (UTC). Nothing may be charged after it.</param>
/// <param name="MerchantSettings">
/// The plug-in's own settings for this merchant as a JSON object, e.g. {"bankMerchantId":"BANK-MERCH-001"}.
/// The core stores them encrypted and does not know their content.
/// </param>
public sealed record PaymentContext(
    Guid TransactionId,
    decimal Amount,
    string Currency,
    DateTime ExpiresAt,
    string MerchantSettings)
{
    // Settings can contain secrets, so they are left out of the text that could end up in a log.
    public override string ToString() => $"Payment of {Amount} {Currency} for transaction {TransactionId}";
}
