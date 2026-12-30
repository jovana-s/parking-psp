namespace Bank.Domain.Tests.Qr;

public class IpsQrCodeTests
{
    /// <summary>The official validator (https://nbs.rs/QRcode/api/qr/v1/validate) confirmed this text.</summary>
    private const string Valid = "K:PR|V:01|C:1|R:999000000000001218|N:Test doo|I:RSD110,00|SF:221|RO:9714123412";

    [Fact]
    public void The_text_has_the_order_and_format_of_the_recommendations()
    {
        var code = IpsQrCode.Create("999000000000001218", "Test doo", 110m, PaymentReference.Create("123412"));

        Assert.Equal(Valid, code.ToText());
        Assert.True(IpsQrCode.TryParse(Valid, out var parsed, out _));
        Assert.Equal(code, parsed);
    }

    [Fact]
    public void A_payee_name_is_adapted_to_the_code()
    {
        var name = IpsQrCode.Create("999000000000001218", $"Đorđe | sin{new string('x', 100)}", 1m, PaymentReference.Create("1")).PayeeName;

        Assert.StartsWith("Đorđe   sin", name);
        Assert.Equal(70, name.Length);
    }

    [Theory]
    [InlineData("I:RSD110,00", "I:RSD1025,", 1025)]
    [InlineData("I:RSD110,00", "I:RSD1025,1", 1025.1)]
    [InlineData("I:RSD110,00", "I:RSD0,01", 0.01)]
    [InlineData("SF:221", "SF:289|S:Parking", 110)]
    [InlineData("|RO:9714123412", "", 110)]
    [InlineData("RO:9714123412", "RO:0014-1234-12", 110)]
    [InlineData("N:Test doo", "N:Test doo\r\nBeograd", 110)]
    public void Other_valid_codes_are_read(string from, string to, decimal amount)
    {
        Assert.True(IpsQrCode.TryParse(Valid.Replace(from, to), out var code, out var error), error);
        Assert.Equal(amount, code!.AmountRsd);
    }

    [Theory]
    [InlineData("K:PR", "K:XX")]
    [InlineData("K:PR", " K:PR")]
    [InlineData("|N:Test doo", "")]                                 // a required tag is missing
    [InlineData("SF:221", "SF:221|S:")]                             // empty
    [InlineData("SF:221", "SF:221|SF:221")]                         // repeated
    [InlineData("SF:221", "SF:221|X:1")]                            // unknown
    [InlineData("RO:9714123412", "RO:9714123412|")]                 // ends with a separator
    [InlineData("R:999000000000001218", "R:999000000000001219")]    // wrong control number
    [InlineData("R:999000000000001218", "R:999-0000000000012-18")]
    [InlineData("I:RSD110,00", "I:RSD110.00")]
    [InlineData("I:RSD110,00", "I:RSD110")]
    [InlineData("I:RSD110,00", "I:RSD,01")]
    [InlineData("I:RSD110,00", "I:EUR110,00")]
    [InlineData("SF:221", "SF:321")]
    [InlineData("RO:9714123412", "RO:9715123412")]                  // wrong control number by model 97
    [InlineData("RO:9714123412", "RO:9714123412\n")]
    public void A_text_that_breaks_a_rule_is_not_accepted(string from, string to)
    {
        Assert.False(IpsQrCode.TryParse(Valid.Replace(from, to), out var code, out var error));
        Assert.Null(code);
        Assert.NotNull(error);
    }

    [Theory]
    [InlineData(1.00, 117.46)]
    [InlineData(2.50, 293.65)] // 293.64525
    public void An_amount_in_euros_is_converted_and_rounded(decimal amount, decimal expected)
    {
        Assert.Equal(expected, new ExchangeRate { Rate = 117.4581m }.Convert(amount));
    }
}
