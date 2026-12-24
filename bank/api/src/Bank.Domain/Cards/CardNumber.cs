namespace Bank.Domain;

/// <summary>Rules for a card number (PAN): 16 digits, a prefix that belongs to an accepted brand and the Luhn check digit.</summary>
public static class CardNumber
{
    private const int Length = 16;

    /// <summary>
    /// Luhn formula: from the right, every second digit is doubled (minus 9 if above 9), and the sum must be
    /// divisible by 10. It catches a mistyped digit, but says nothing about whether the card exists.
    /// </summary>
    public static bool PassesLuhn(string digits)
    {
        if (digits.Length == 0 || !digits.All(char.IsAsciiDigit))
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var digit = digits[^(i + 1)] - '0';
            if (i % 2 == 1)
            {
                digit *= 2;
                if (digit > 9)
                {
                    digit -= 9;
                }
            }

            sum += digit;
        }

        return sum % 10 == 0;
    }

    /// <returns>Null when the number does not belong to an accepted brand.</returns>
    public static CardBrand? BrandOf(string digits)
    {
        if (digits.Length != Length || !digits.All(char.IsAsciiDigit))
        {
            return null;
        }

        var prefix = int.Parse(digits[..4]);
        return prefix switch
        {
            >= 4000 and <= 4999 => CardBrand.Visa,
            >= 5100 and <= 5599 or >= 2221 and <= 2720 => CardBrand.Mastercard,
            9891 => CardBrand.Dina,
            _ => null,
        };
    }

    public static bool IsValid(string? pan) => pan is not null && BrandOf(pan) is not null && PassesLuhn(pan);

    /// <summary>Creates a valid number of the bank's own cards.</summary>
    /// <param name="account">The part that differs from card to card, 9 digits.</param>
    public static string Create(CardBrand brand, string account)
    {
        if (account.Length != 9 || !account.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("The account part must have exactly 9 digits.", nameof(account));
        }

        // The first 6 digits (BIN) identify the issuing bank. These are made up.
        var withoutCheck = brand switch
        {
            CardBrand.Visa => "400099",
            CardBrand.Mastercard => "510099",
            CardBrand.Dina => "989199",
            _ => throw new ArgumentOutOfRangeException(nameof(brand)),
        } + account;

        return Enumerable.Range(0, 10).Select(check => $"{withoutCheck}{check}").Single(PassesLuhn);
    }
}
