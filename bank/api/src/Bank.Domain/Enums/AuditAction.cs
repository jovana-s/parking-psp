namespace Bank.Domain;

/// <summary>What the audit log records: access and administration. The payments themselves are in <see cref="BankTransaction"/>.</summary>
public enum AuditAction
{
    CustomerSignIn,
    /// <summary>A PSP request without a valid signature. Accepted ones are not recorded, because each leaves its own payment or refund.</summary>
    PspRequestRejected,
    RefundRefused,
    PspRegistered,
    PspKeyIssued,
    MerchantRegistered,
    AccountOpened,
    CardIssued,
    CustomerRegistered,
    AuditLogVerified,
}
