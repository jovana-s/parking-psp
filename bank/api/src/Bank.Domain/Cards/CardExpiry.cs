namespace Bank.Domain;

/// <summary>Expiry date of a card, written as MM/YY. The card is valid until the end of that month.</summary>
public readonly record struct CardExpiry(int Month, int Year)
{
    public static bool TryParse(string? text, out CardExpiry expiry)
    {
        expiry = default;
        if (text is not { Length: 5 } || text[2] != '/' || !(text[..2] + text[3..]).All(char.IsAsciiDigit))
        {
            return false;
        }

        var month = int.Parse(text[..2]);
        if (month is < 1 or > 12)
        {
            return false;
        }

        expiry = new CardExpiry(month, 2000 + int.Parse(text[3..]));
        return true;
    }

    public bool IsPast(DateTime now) => now >= new DateTime(Year, Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1);

    public override string ToString() => $"{Month:D2}/{Year % 100:D2}";
}
