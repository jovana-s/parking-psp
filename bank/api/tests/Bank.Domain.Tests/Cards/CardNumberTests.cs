namespace Bank.Domain.Tests.Cards;

public class CardNumberTests
{
    [Theory]
    // Published test numbers of the card brands.
    [InlineData("4111111111111111", true)]
    [InlineData("5555555555554444", true)]
    [InlineData("2223003122003222", true)]
    // One wrong digit, two swapped digits, too short, not digits, and a brand that is not accepted (American Express).
    [InlineData("4111111111111112", false)]
    [InlineData("5555555555545444", false)]
    [InlineData("411111111111111", false)]
    [InlineData("4111 1111 1111 1111", false)]
    [InlineData("378282246310005", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_a_complete_number_of_an_accepted_brand_is_valid(string? pan, bool expected)
    {
        Assert.Equal(expected, CardNumber.IsValid(pan));
    }

    [Theory]
    [InlineData(CardBrand.Visa)]
    [InlineData(CardBrand.Mastercard)]
    [InlineData(CardBrand.Dina)]
    public void A_created_number_is_valid_and_belongs_to_its_brand(CardBrand brand)
    {
        var pan = CardNumber.Create(brand, "123456789");

        Assert.True(CardNumber.IsValid(pan));
        Assert.Equal(brand, CardNumber.BrandOf(pan));
    }
}
