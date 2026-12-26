namespace Bank.Domain.Tests.Payments;

public class PaymentRequestTests
{
    private static readonly DateTime Now = new(2026, 12, 18, 13, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void A_new_request_waits_for_the_customer()
    {
        var request = NewRequest();

        Assert.Equal(PaymentRequestStatus.Created, request.Status);
        Assert.Equal(110m, request.Amount);
    }

    [Theory]
    [InlineData(0, "RSD", "000001")]
    [InlineData(-1, "RSD", "000001")]
    [InlineData(10.555, "RSD", "000001")]
    [InlineData(1_000_000.01, "RSD", "000001")]
    [InlineData(110, "rsd", "000001")]
    [InlineData(110, "RSD", "1")]
    [InlineData(110, "RSD", "00000A")]
    public void An_invalid_request_cannot_exist(decimal amount, string currency, string stan)
    {
        Assert.ThrowsAny<ArgumentException>(() => NewRequest(amount, currency, stan));
    }

    [Fact]
    public void A_request_cannot_be_opened_after_the_deadline()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NewRequest(expiresAt: Now));
    }

    [Fact]
    public void An_unpaid_request_expires_only_after_its_deadline_and_can_never_be_paid_again()
    {
        var request = NewRequest();

        Assert.False(request.ExpireIfUnpaid(Now.AddMinutes(10).AddMilliseconds(-1)));
        Assert.True(request.ExpireIfUnpaid(Now.AddMinutes(10)));

        Assert.Equal(PaymentRequestStatus.Expired, request.Status);
        // Not even if another clock is behind and still shows a time before the deadline.
        Assert.False(request.CanBePaid(Now));
    }

    [Theory]
    [InlineData(true, PaymentRequestStatus.Completed)]
    [InlineData(false, PaymentRequestStatus.Failed)]
    public void A_finished_request_never_expires(bool approved, PaymentRequestStatus expected)
    {
        var request = NewRequest();
        request.Finish(approved, Now);

        Assert.False(request.ExpireIfUnpaid(Now.AddDays(1)));
        Assert.Equal(expected, request.Status);
    }

    private static PaymentRequest NewRequest(decimal amount = 110m, string currency = "RSD", string stan = "000001", DateTime? expiresAt = null) =>
        PaymentRequest.Create("payment-1", Guid.NewGuid(), stan, Now, amount, currency, PayMethod.Card, expiresAt ?? Now.AddMinutes(10), Now);
}
