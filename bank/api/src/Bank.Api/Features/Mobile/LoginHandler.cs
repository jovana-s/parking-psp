using System.Data;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Audit;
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
    BankDbContext db, CustomerPasswordHasher hasher, CustomerTokens tokens, TimeProvider clock, AuditLog auditLog)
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
            // The entered name is not recorded: people sometimes type the password into the wrong field.
            return await Refuse("customer:unknown", "unknown username");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (customer.IsLocked(now))
        {
            return await Refuse($"customer:{customer.Username}", "sign-in is locked");
        }

        if (!isCorrect)
        {
            customer.SignInFailed(now);
            return await Refuse($"customer:{customer.Username}", $"wrong password, attempt {customer.FailedAttempts}");
        }

        customer.SignInSucceeded();
        await auditLog.Add(AuditAction.CustomerSignIn, $"customer:{customer.Username}", null, succeeded: true, null, ct);
        await transaction.CommitAsync(ct);

        var token = tokens.Issue(customer);
        return new LoginResponse(token.Value, token.ExpiresAt, customer.FullName);

        async Task<Error> Refuse(string actor, string reason)
        {
            await auditLog.Add(AuditAction.CustomerSignIn, actor, null, succeeded: false, reason, ct);
            await transaction.CommitAsync(ct);
            return InvalidCredentials;
        }
    }
}
