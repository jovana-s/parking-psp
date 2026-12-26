using System.Security.Cryptography;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;

namespace Bank.Api.Features.Accounts;

/// <param name="Balance">Opening balance, so that the customer has something to pay with.</param>
public sealed record OpenAccountCommand(string Currency, decimal Balance);

public sealed record OpenedAccount(string AccountNumber, string Currency, decimal Balance);

/// <summary>Opens a customer's account. A merchant's account is opened when the merchant is registered.</summary>
public sealed class OpenAccountHandler(BankDbContext db, TimeProvider clock)
{
    private const decimal MaxBalance = 1_000_000_000m;

    public async Task<Result<OpenedAccount>> Handle(OpenAccountCommand command, CancellationToken ct)
    {
        if (!AccountRules.Currencies.Contains(command.Currency))
        {
            return AccountRules.CurrencyNotSupported;
        }

        if (command.Balance is < 0 or > MaxBalance || decimal.Round(command.Balance, 2) != command.Balance)
        {
            return new Error(ErrorType.Validation, "invalid_balance",
                $"The balance must be between 0 and {MaxBalance:0} and have at most two decimals.");
        }

        var account = AccountRules.Create(AccountType.Customer, command.Currency, clock.GetUtcNow().UtcDateTime, command.Balance);
        db.Accounts.Add(account);
        await db.SaveChangesAsync(ct);

        return new OpenedAccount(account.AccountNumber, account.Currency, account.Balance);
    }
}

internal static class AccountRules
{
    /// <summary>Currencies the bank supports.</summary>
    public static readonly string[] Currencies = ["RSD", "EUR"];

    public static readonly Error CurrencyNotSupported =
        new(ErrorType.Validation, "currency_not_supported", $"The currency must be one of: {string.Join(", ", Currencies)}.");

    public static Account Create(AccountType type, string currency, DateTime now, decimal balance = 0) => new()
    {
        Id = Guid.CreateVersion7(now),
        // 13 random digits. A repeated number is almost impossible, and the unique index would refuse it.
        AccountNumber = AccountNumber.Create(long.Parse(RandomNumberGenerator.GetString("0123456789", 13))),
        Currency = currency,
        AccountType = type,
        Balance = balance,
        CreatedAt = now,
    };
}
