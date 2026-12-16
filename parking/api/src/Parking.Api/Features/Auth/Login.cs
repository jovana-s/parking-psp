using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Security;
using Parking.Domain;

namespace Parking.Api.Features.Auth;

public sealed record LoginCommand(string? Email, string? Password);

/// <summary>The token goes only into the cookie, and the user data into the response body.</summary>
public sealed record LoginResult(AccessToken Token, UserResponse User);

public sealed class LoginHandler(ParkingDbContext db, IPasswordHasher hasher, ITokenService tokens)
{
    // Always the same error, so that the response does not reveal whether the account exists.
    private static readonly Error InvalidCredentials =
        new(ErrorType.Unauthorized, "invalid_credentials", "Invalid email or password.");

    public async Task<Result<LoginResult>> Handle(LoginCommand command, CancellationToken ct)
    {
        var email = User.NormalizeEmail(command.Email);
        var password = command.Password ?? string.Empty;

        if (password.Length > User.MaxPasswordLength)
        {
            return InvalidCredentials;
        }

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email, ct);

        // Runs for an unknown user too, so that the response time is the same.
        if (!hasher.Verify(password, user?.PasswordHash) || user is null)
        {
            return InvalidCredentials;
        }

        return new LoginResult(tokens.Issue(user), new UserResponse(user.Id, user.Email, user.FullName));
    }
}
