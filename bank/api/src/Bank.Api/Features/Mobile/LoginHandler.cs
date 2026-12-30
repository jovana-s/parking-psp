using System.Data;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Mobile;

public sealed record LoginCommand(string? Username, string? Password)
{
    /// <summary>Keeps the password out of logs, whoever writes the whole record there.</summary>
    public override string ToString() => nameof(LoginCommand);
}

public sealed record LoginResponse(string AccessToken, DateTime ExpiresAt, string FullName);

/// <summary>Signs a customer in to the mobile app. Several wrong passwords in a row lock the sign-in for a while.</summary>
public sealed class LoginHandler(
    BankDbContext db, CustomerPasswordHasher hasher, CustomerTokens tokens, TimeProvider clock, ILogger<LoginHandler> logger)
{
    // Always the same error, so that the answer reveals neither whether the customer exists nor whether the sign-in is locked.
    private static readonly Error InvalidCredentials = new(ErrorType.Unauthorized, "invalid_credentials",
        "Invalid username or password, or the sign-in is locked after too many attempts.");

    public async Task<Result<LoginResponse>> Handle(LoginCommand command, CancellationToken ct)
    {
        var username = Customer.NormalizeUsername(command.Username);
        var password = command.Password ?? string.Empty;
        if (password.Length > Customer.MaxPasswordLength)
        {
            return InvalidCredentials;
        }

        // The row is locked until the commit, so simultaneous guesses are checked and counted one by one. Without it, a hundred
        // guesses sent at the same moment would all be checked before the first one is counted.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        var customer = await db.Customers
            .FromSql($"SELECT * FROM customers WHERE username = {username} FOR UPDATE")
            .SingleOrDefaultAsync(ct);

        // Runs for an unknown customer and a locked sign-in too, so that the response time is the same.
        var isCorrect = hasher.Verify(password, customer?.PasswordHash);
        if (customer is null)
        {
            logger.LogWarning("Sign-in refused: unknown username");
            return InvalidCredentials;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (customer.IsLocked(now))
        {
            logger.LogWarning("Sign-in of customer {CustomerId} refused: locked until {LockedUntil:O}", customer.Id, customer.LockedUntil);
            return InvalidCredentials;
        }

        if (isCorrect)
        {
            customer.SignInSucceeded();
        }
        else
        {
            customer.SignInFailed(now);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        if (!isCorrect)
        {
            logger.LogWarning("Sign-in of customer {CustomerId} refused: wrong password, attempt {FailedAttempts}", customer.Id, customer.FailedAttempts);
            return InvalidCredentials;
        }

        logger.LogInformation("Customer {CustomerId} signed in", customer.Id);
        var token = tokens.Issue(customer);
        return new LoginResponse(token.Value, token.ExpiresAt, customer.FullName);
    }
}
