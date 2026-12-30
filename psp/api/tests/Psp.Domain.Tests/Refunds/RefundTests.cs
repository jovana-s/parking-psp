namespace Psp.Domain.Tests.Refunds;

public class RefundTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(0, 30)]
    [InlineData(300, 300)]     // the waits double...
    [InlineData(86_400, 3_600)] // ...but there is at least one attempt an hour
    public void A_refund_without_an_answer_is_sent_again_less_and_less_often(int secondsAfterRequest, int expectedWait)
    {
        var refund = NewRefund();
        var now = Now.AddSeconds(secondsAfterRequest);

        refund.ScheduleNextAttempt(now);

        Assert.Equal(now.AddSeconds(expectedWait), refund.NextAttemptAt);
    }

    [Fact]
    public void A_refund_ends_once_and_is_not_sent_any_more()
    {
        var completed = NewRefund();
        completed.Complete(Now);
        var failed = NewRefund();
        failed.Fail("not_refundable");

        Assert.Equal((RefundStatus.Completed, null), (completed.Status, completed.NextAttemptAt));
        Assert.Equal((RefundStatus.Failed, null), (failed.Status, failed.NextAttemptAt));
        Assert.Throws<InvalidOperationException>(() => completed.Fail("late"));
        Assert.Throws<InvalidOperationException>(() => failed.Complete(Now));
    }

    private static Refund NewRefund() => new(
        Transaction.Create(Guid.NewGuid(), "order-1", 110m, "RSD", Now, Now.AddMinutes(10), "token", Now),
        Guid.NewGuid(), "SERVICE_NOT_PROVIDED", Now);
}
