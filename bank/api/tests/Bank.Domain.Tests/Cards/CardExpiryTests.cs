namespace Bank.Domain.Tests.Cards;

public class CardExpiryTests
{
    [Theory]
    [InlineData("12/29", true)]
    [InlineData("01/30", true)]
    [InlineData("13/29", false)]
    [InlineData("00/29", false)]
    [InlineData("1/29", false)]
    [InlineData("12/2029", false)]
    [InlineData("12-29", false)]
    [InlineData("1a/29", false)]
    [InlineData(null, false)]
    public void Only_the_MM_YY_format_is_accepted(string? text, bool expected)
    {
        Assert.Equal(expected, CardExpiry.TryParse(text, out var expiry));
        Assert.True(!expected || expiry.ToString() == text);
    }

    [Fact]
    public void A_card_is_valid_until_the_end_of_its_last_month()
    {
        var expiry = new CardExpiry(12, 2026);

        Assert.False(expiry.IsPast(new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Utc)));
        Assert.True(expiry.IsPast(new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
    }
}
