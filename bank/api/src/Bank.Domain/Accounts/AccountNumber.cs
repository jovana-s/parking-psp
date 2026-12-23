namespace Bank.Domain;

/// <summary>
/// Serbian account number: 18 digits, of which 3 are the bank, 13 the account and 2 the control number
/// (ISO 7064, MOD 97-10), so a mistyped number is recognized without asking the bank.
/// </summary>
public static class AccountNumber
{
    /// <summary>Made-up code of the simulated bank.</summary>
    public const string BankCode = "999";

    /// <param name="number">The number of the account within the bank, at most 13 digits.</param>
    public static string Create(long number)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(number, 9_999_999_999_999);

        var withoutControl = $"{BankCode}{number:D13}";
        var control = 98 - long.Parse(withoutControl) * 100 % 97;
        return $"{withoutControl}{control:D2}";
    }

    public static bool IsValid(string? accountNumber) =>
        accountNumber is { Length: 18 }
        && accountNumber.All(char.IsAsciiDigit)
        && long.Parse(accountNumber) % 97 == 1;
}
