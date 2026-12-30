using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Customers;

/// <param name="AccountNumber">An existing customer account in RSD. If it has a card, the card and the app spend the same money.</param>
public sealed record RegisterCustomerCommand(string Username, string FullName, string Password, string AccountNumber)
{
    /// <summary>Keeps the password out of logs, whoever writes the whole record there.</summary>
    public override string ToString() => $"RegisterCustomerCommand {Username}";
}

public sealed record RegisteredCustomer(string Username, string AccountNumber);

/// <summary>Lets the owner of an account sign in to the mobile app.</summary>
public sealed class RegisterCustomerHandler(BankDbContext db, CustomerPasswordHasher hasher, TimeProvider clock)
{
    private const int MaxFullNameLength = 100;

    public async Task<Result<RegisteredCustomer>> Handle(RegisterCustomerCommand command, CancellationToken ct)
    {
        var username = Customer.NormalizeUsername(command.Username);
        if (username.Length is < 3 or > 50 || !username.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
        {
            return new Error(ErrorType.Validation, "invalid_username", "The username must have 3 to 50 letters, digits, dots, underscores and hyphens.");
        }

        var fullName = command.FullName.Trim();
        if (fullName.Length is 0 or > MaxFullNameLength)
        {
            return new Error(ErrorType.Validation, "invalid_full_name", $"The full name must have 1 to {MaxFullNameLength} characters.");
        }

        if (command.Password.Length is < Customer.MinPasswordLength or > Customer.MaxPasswordLength)
        {
            return new Error(ErrorType.Validation, "invalid_password",
                $"The password must have {Customer.MinPasswordLength} to {Customer.MaxPasswordLength} characters.");
        }

        var account = await db.Accounts.SingleOrDefaultAsync(
            a => a.AccountNumber == command.AccountNumber && a.AccountType == AccountType.Customer, ct);
        if (account is null)
        {
            return new Error(ErrorType.NotFound, "account_not_found", "There is no customer account with that number.");
        }

        if (account.Currency != "RSD")
        {
            return new Error(ErrorType.Validation, "account_not_in_rsd", "The app pays with IPS QR codes, which are always in RSD.");
        }

        if (account.CustomerId is not null)
        {
            return new Error(ErrorType.Conflict, "account_taken", "The account already belongs to a customer.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var customer = new Customer
        {
            Id = Guid.CreateVersion7(now),
            Username = username,
            PasswordHash = hasher.Hash(command.Password),
            FullName = fullName,
            CreatedAt = now,
        };
        db.Customers.Add(customer);
        account.CustomerId = customer.Id;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_customers_username"))
        {
            return new Error(ErrorType.Conflict, "username_taken", $"The username {username} is already taken.");
        }

        return new RegisteredCustomer(username, account.AccountNumber);
    }
}
