namespace Bank.Domain;

/// <summary>
/// Reference number by model 97, written as in the RO tag: "97", a control number of 2 digits and the number itself. The control
/// number is calculated like in an account number (ISO 7064, MOD 97-10), so a wrong digit is recognized without asking the bank.
/// </summary>
public static class PaymentReference
{
    private const string Model97 = "97";

    /// <param name="number">Digits only, at most 21: the RO tag has 25 characters, and 4 are the model and the control number.</param>
    public static string Create(string number)
    {
        if (number is not { Length: > 0 and <= 21 } || !number.All(char.IsAsciiDigit))
        {
            throw new ArgumentException("The number must have 1 to 21 digits.", nameof(number));
        }

        return $"{Model97}{ControlNumber(number):D2}{number}";
    }

    /// <summary>Only numbers by model 97 have a control number to check. For the others only the characters are checked.</summary>
    public static bool IsValid(string? reference)
    {
        if (reference is not { Length: >= 3 and <= 25 } || !reference.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
            || !reference[..2].All(char.IsAsciiDigit))
        {
            return false;
        }

        if (!reference.StartsWith(Model97, StringComparison.Ordinal))
        {
            return true;
        }

        return reference.Length > 4
            && !reference.Contains('-')
            && int.TryParse(reference.AsSpan(2, 2), out var control)
            && control == ControlNumber(reference[4..]);
    }

    private static int ControlNumber(string number)
    {
        // The remainder is calculated digit by digit, because the whole number is too long for an integer.
        var remainder = 0;
        foreach (var c in number)
        {
            // A letter counts as two digits: A is 10, B is 11, ... Z is 35.
            var value = char.IsAsciiDigit(c) ? c - '0' : char.ToUpperInvariant(c) - 'A' + 10;
            remainder = (remainder * (value < 10 ? 10 : 100) + value) % 97;
        }

        return 98 - remainder * 100 % 97;
    }
}
