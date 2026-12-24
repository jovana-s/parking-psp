namespace Bank.Domain;

/// <summary>
/// Money reserved by one approved payment. The sum of the active holds of an account is its <see cref="Account.Reserved"/>.
/// </summary>
public class Hold
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid BankTransactionId { get; set; }
    public decimal Amount { get; set; }
    public HoldStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
}
