namespace Bank.Domain.Tests.Accounts;

public class AccountNumberTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(9_999_999_999_999)]
    public void A_created_number_has_a_correct_control_number(long number)
    {
        var accountNumber = AccountNumber.Create(number);

        Assert.StartsWith(AccountNumber.BankCode, accountNumber);
        Assert.True(AccountNumber.IsValid(accountNumber));
    }

    [Fact]
    public void A_mistyped_number_is_recognized()
    {
        var accountNumber = AccountNumber.Create(1234567890123);

        // One wrong digit and two swapped digits, the most common mistakes.
        Assert.False(AccountNumber.IsValid(accountNumber.Replace("456", "466")));
        Assert.False(AccountNumber.IsValid(accountNumber.Replace("456", "546")));
        Assert.False(AccountNumber.IsValid(accountNumber[1..]));
        Assert.False(AccountNumber.IsValid(null));
    }
}
