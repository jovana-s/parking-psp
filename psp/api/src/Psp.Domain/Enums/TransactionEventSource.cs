namespace Psp.Domain;

/// <summary>What caused a status change of a transaction.</summary>
public enum TransactionEventSource
{
    /// <summary>A signed request of the merchant (creating the transaction, requesting a refund).</summary>
    Merchant,
    /// <summary>The customer on the payment page (choosing a payment method).</summary>
    Customer,
    /// <summary>A signed outcome sent by the payment service (e.g. the bank's callback).</summary>
    PaymentCallback,
    /// <summary>The PSP asked the payment service for the status (fallback when a callback is lost).</summary>
    StatusCheck,
    /// <summary>A background job of the PSP (e.g. expiry of a transaction without a chosen method).</summary>
    System,
}
