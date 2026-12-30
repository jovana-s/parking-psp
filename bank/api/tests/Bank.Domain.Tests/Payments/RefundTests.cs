namespace Bank.Domain.Tests.Payments;

public class RefundTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_refund_gives_back_the_whole_amount_once()
    {
        var transaction = NewTransaction(declineReason: null);
        var hold = NewHold(transaction);

        var refund = transaction.Refund(hold, Guid.NewGuid(), "SERVICE_NOT_PROVIDED", Now);

        Assert.Equal((110m, "RSD", transaction.Id), (refund.Amount, refund.Currency, refund.BankTransactionId));
        Assert.Equal((BankTransactionStatus.Refunded, HoldStatus.Released), (transaction.Status, hold.Status));
        Assert.Throws<InvalidOperationException>(() => transaction.Refund(hold, Guid.NewGuid(), "SERVICE_NOT_PROVIDED", Now));
    }

    [Fact]
    public void A_declined_payment_and_the_hold_of_another_payment_cannot_be_refunded()
    {
        var declined = NewTransaction(DeclineReason.InsufficientFunds);
        var approved = NewTransaction(declineReason: null);

        Assert.Throws<InvalidOperationException>(() => declined.Refund(NewHold(declined), Guid.NewGuid(), "SERVICE_NOT_PROVIDED", Now));
        Assert.Throws<InvalidOperationException>(() => approved.Refund(NewHold(declined), Guid.NewGuid(), "SERVICE_NOT_PROVIDED", Now));
        Assert.Equal(BankTransactionStatus.Approved, approved.Status);
    }

    private static BankTransaction NewTransaction(DeclineReason? declineReason) => BankTransaction.Create(
        PaymentRequest.Create("payment", Guid.NewGuid(), "000001", Now, 110m, "RSD", PayMethod.Card, Now.AddMinutes(10), Now),
        new Card { Id = Guid.NewGuid(), AccountId = Guid.NewGuid() }, declineReason, Now);

    private static Hold NewHold(BankTransaction transaction) =>
        new() { Id = Guid.NewGuid(), BankTransactionId = transaction.Id, Amount = transaction.Amount, Status = HoldStatus.Active };
}
