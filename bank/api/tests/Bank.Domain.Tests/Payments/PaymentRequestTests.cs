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

    private static PaymentRequest NewRequest(decimal amount = 110m, string currency = "RSD", string stan = "000001", DateTime? expiresAt = null) =>
        PaymentRequest.Create("payment-1", Guid.NewGuid(), stan, Now, amount, currency, PayMethod.Card, expiresAt ?? Now.AddMinutes(10), Now);
}
