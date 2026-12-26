namespace Psp.Domain.Tests.Transactions;

public class TransactionTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 13, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime Deadline = Now.AddMinutes(10);
    private static readonly Guid Card = Guid.NewGuid();
    private const string GlobalId = "9b2f4e1a-7c3d-4a5b-8e6f-0a1b2c3d4e5f";

    [Fact]
    public void A_new_transaction_is_initiated_and_recorded()
    {
        var transaction = NewTransaction();

        Assert.Equal(TransactionStatus.Initiated, transaction.Status);
        var created = Assert.Single(transaction.Events);
        Assert.Null(created.FromStatus);
        Assert.Equal(TransactionStatus.Initiated, created.ToStatus);
        Assert.Equal(TransactionEventSource.Merchant, created.Source);
    }

    [Theory]
    [InlineData(0, "RSD")]
    [InlineData(-1, "RSD")]
    [InlineData(10.555, "RSD")]
    [InlineData(1_000_000.01, "RSD")]
    [InlineData(110, "rsd")]
    [InlineData(110, "DINAR")]
    public void An_invalid_amount_or_currency_cannot_exist(decimal amount, string currency)
    {
        Assert.ThrowsAny<ArgumentException>(() =>
            Transaction.Create(Guid.NewGuid(), "order-1", amount, currency, Now, Deadline, "token", Now));
    }

    [Fact]
    public void Choosing_a_method_locks_it()
    {
        var transaction = NewTransaction();

        Assert.Equal(TransitionResult.Applied, transaction.ChoosePaymentMethod(Card, Now));
        Assert.Equal(TransactionStatus.AwaitingPayment, transaction.Status);
        Assert.Equal(Card, transaction.PaymentMethodId);

        // Reopening the link with the same method leads to the same payment; another method is refused.
        Assert.Equal(TransitionResult.Unchanged, transaction.ChoosePaymentMethod(Card, Now));
        Assert.Equal(TransitionResult.Rejected, transaction.ChoosePaymentMethod(Guid.NewGuid(), Now));
        Assert.Equal(Card, transaction.PaymentMethodId);
        Assert.Equal(2, transaction.Events.Count);
    }

    [Fact]
    public void A_method_cannot_be_chosen_after_the_deadline()
    {
        var transaction = NewTransaction();

        Assert.Equal(TransitionResult.Rejected, transaction.ChoosePaymentMethod(Card, Deadline));
        Assert.Equal(TransactionStatus.Initiated, transaction.Status);
    }

    [Fact]
    public void Only_a_transaction_waiting_for_the_bank_can_succeed()
    {
        var transaction = NewTransaction();

        Assert.Equal(TransitionResult.Rejected, transaction.MarkSucceeded(GlobalId, Now, TransactionEventSource.PaymentCallback, Now));
        Assert.Equal(TransactionStatus.Initiated, transaction.Status);
    }

    [Fact]
    public void A_repeated_outcome_changes_nothing()
    {
        var transaction = AwaitingPayment();
        var paidAt = Now.AddMinutes(2);

        Assert.Equal(TransitionResult.Applied, transaction.MarkSucceeded(GlobalId, paidAt, TransactionEventSource.PaymentCallback, Now));
        // The status check reports the same outcome after the callback.
        Assert.Equal(TransitionResult.Unchanged, transaction.MarkSucceeded(GlobalId, paidAt, TransactionEventSource.StatusCheck, Now));

        Assert.Equal(TransactionStatus.Success, transaction.Status);
        Assert.Equal(GlobalId, transaction.GlobalTransactionId);
        Assert.Equal(paidAt, transaction.AcquirerTimestamp);
        Assert.Equal(3, transaction.Events.Count);
    }

    [Fact]
    public void A_final_outcome_never_changes()
    {
        var paid = AwaitingPayment();
        paid.MarkSucceeded(GlobalId, Now, TransactionEventSource.PaymentCallback, Now);
        Assert.Equal(TransitionResult.Rejected, paid.MarkSucceeded("another-id", Now, TransactionEventSource.PaymentCallback, Now));
        Assert.Equal(TransitionResult.Rejected, paid.MarkFailed(GlobalId, Now, "insufficient_funds", TransactionEventSource.PaymentCallback, Now));
        Assert.Equal(TransitionResult.Rejected, paid.Expire(TransactionEventSource.StatusCheck, Deadline));
        Assert.Equal(GlobalId, paid.GlobalTransactionId);

        var declined = AwaitingPayment();
        declined.MarkFailed(GlobalId, Now, "insufficient_funds", TransactionEventSource.PaymentCallback, Now);
        Assert.Equal(TransitionResult.Rejected, declined.MarkSucceeded(GlobalId, Now, TransactionEventSource.StatusCheck, Now));
        Assert.Equal(TransactionStatus.Failed, declined.Status);
    }

    [Fact]
    public void Without_a_method_the_transaction_expires_only_after_the_deadline()
    {
        var transaction = NewTransaction();

        Assert.Equal(TransitionResult.Rejected, transaction.Expire(TransactionEventSource.System, Deadline.AddSeconds(-1)));
        Assert.Equal(TransitionResult.Applied, transaction.Expire(TransactionEventSource.System, Deadline));
        Assert.Equal(TransactionStatus.Expired, transaction.Status);
        Assert.Equal(TransitionResult.Rejected, transaction.ChoosePaymentMethod(Card, Deadline));
    }

    [Fact]
    public void A_refund_returns_a_paid_transaction_or_leaves_it_paid()
    {
        var transaction = AwaitingPayment();
        transaction.MarkSucceeded(GlobalId, Now, TransactionEventSource.PaymentCallback, Now);

        Assert.Equal(TransitionResult.Applied, transaction.RequestRefund("SERVICE_NOT_PROVIDED", Now));
        Assert.Equal(TransitionResult.Applied, transaction.RejectRefund("not_refundable", TransactionEventSource.PaymentCallback, Now));
        Assert.Equal(TransactionStatus.Success, transaction.Status);

        Assert.Equal(TransitionResult.Applied, transaction.RequestRefund("SERVICE_NOT_PROVIDED", Now));
        Assert.Equal(TransitionResult.Applied, transaction.CompleteRefund(TransactionEventSource.PaymentCallback, Now));
        Assert.Equal(TransactionStatus.Refunded, transaction.Status);
        Assert.True(transaction.Status.IsFinal());
    }

    [Fact]
    public void Only_a_paid_transaction_can_be_refunded()
    {
        var declined = AwaitingPayment();
        declined.MarkFailed(GlobalId, Now, "insufficient_funds", TransactionEventSource.PaymentCallback, Now);

        Assert.Equal(TransitionResult.Rejected, declined.RequestRefund("SERVICE_NOT_PROVIDED", Now));
        Assert.Equal(TransitionResult.Rejected, NewTransaction().RequestRefund("SERVICE_NOT_PROVIDED", Now));
    }

    [Fact]
    public void Every_change_is_recorded_in_order()
    {
        var transaction = NewTransaction();
        transaction.ChoosePaymentMethod(Card, Now.AddMinutes(1));
        transaction.MarkSucceeded(GlobalId, Now.AddMinutes(2), TransactionEventSource.StatusCheck, Now.AddMinutes(3));
        transaction.RequestRefund("SERVICE_NOT_PROVIDED", Now.AddMinutes(4));
        transaction.CompleteRefund(TransactionEventSource.PaymentCallback, Now.AddMinutes(5));

        Assert.Collection(transaction.Events,
            e => AssertEvent(e, null, TransactionStatus.Initiated, TransactionEventSource.Merchant, Now),
            e => AssertEvent(e, TransactionStatus.Initiated, TransactionStatus.AwaitingPayment, TransactionEventSource.Customer, Now.AddMinutes(1)),
            e => AssertEvent(e, TransactionStatus.AwaitingPayment, TransactionStatus.Success, TransactionEventSource.StatusCheck, Now.AddMinutes(3)),
            e => AssertEvent(e, TransactionStatus.Success, TransactionStatus.RefundPending, TransactionEventSource.Merchant, Now.AddMinutes(4)),
            e => AssertEvent(e, TransactionStatus.RefundPending, TransactionStatus.Refunded, TransactionEventSource.PaymentCallback, Now.AddMinutes(5)));
        Assert.All(transaction.Events, e => Assert.Equal(transaction.Id, e.TransactionId));
    }

    [Theory]
    [InlineData(-540, 60)]   // 9 minutes before the deadline: every minute
    [InlineData(0, 60)]
    [InlineData(300, 300)]   // after it the waits double...
    [InlineData(86_400, 3_600)] // ...but there is at least one check an hour
    public void A_waiting_transaction_is_checked_every_minute_and_after_the_deadline_less_and_less_often(int secondsAfterDeadline, int expectedWait)
    {
        var transaction = AwaitingPayment();
        var now = Deadline.AddSeconds(secondsAfterDeadline);

        transaction.ScheduleNextCheck(now);

        Assert.Equal(now.AddSeconds(expectedWait), transaction.NextCheckAt);
    }

    [Fact]
    public void A_transaction_that_has_ended_is_not_checked_any_more()
    {
        var transaction = NewTransaction();
        Assert.Equal(Deadline, transaction.NextCheckAt);

        transaction.ChoosePaymentMethod(Card, Now);
        Assert.Equal(Now.AddMinutes(1), transaction.NextCheckAt);

        transaction.MarkSucceeded(GlobalId, Now, TransactionEventSource.PaymentCallback, Now);
        Assert.Null(transaction.NextCheckAt);
    }

    private static Transaction NewTransaction() =>
        Transaction.Create(Guid.NewGuid(), "4f1c2b9e8d7a4c3b9e1f2a3b4c5d6e7f", 110.00m, "RSD", Now, Deadline, "Xk2pQ7vN4rT9wL1mB8sD3a", Now);

    private static Transaction AwaitingPayment()
    {
        var transaction = NewTransaction();
        transaction.ChoosePaymentMethod(Card, Now);
        return transaction;
    }

    private static void AssertEvent(TransactionEvent e, TransactionStatus? from, TransactionStatus to, TransactionEventSource source, DateTime at)
    {
        Assert.Equal(from, e.FromStatus);
        Assert.Equal(to, e.ToStatus);
        Assert.Equal(source, e.Source);
        Assert.Equal(at, e.OccurredAt);
    }
}
