using Bank.Api.Features.Payments;
using Bank.Domain;

namespace Bank.Api.Tests.Payments;

public class CardFormTests
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
    private static readonly CardForm Correct = new("4111 1111 1111 1111", " Ana Anic ", "12/29", "123");

    [Fact]
    public void Correct_data_is_accepted_and_never_written_out_as_text()
    {
        Assert.Empty(Correct.Validate(Now, out var card));

        Assert.Equal(new CardDetails("4111111111111111", "Ana Anic", new CardExpiry(12, 2029), "123"), card);
        Assert.DoesNotContain("411111", $"{Correct} {card}");
        Assert.DoesNotContain("123", $"{Correct} {card}");
    }

    [Theory]
    [InlineData("4111 1111 1111 1112", "Ana Anic", "12/29", "123", "Pan")]
    [InlineData("4111 1111 1111 1111", " ", "12/29", "123", "HolderName")]
    [InlineData("4111 1111 1111 1111", "Ana Anic", "13/29", "123", "Expiry")]
    [InlineData("4111 1111 1111 1111", "Ana Anic", "11/26", "123", "Expiry")]
    [InlineData("4111 1111 1111 1111", "Ana Anic", "12/29", "12a", "Cvv")]
    [InlineData(null, null, null, null, "Cvv,Expiry,HolderName,Pan")]
    public void Every_wrong_field_is_reported(string? pan, string? holder, string? expiry, string? cvv, string expected)
    {
        var wrong = new CardForm(pan, holder, expiry, cvv).Validate(Now, out var card);

        Assert.Equal(expected, string.Join(",", wrong.Order()));
        Assert.Null(card);
    }
}
