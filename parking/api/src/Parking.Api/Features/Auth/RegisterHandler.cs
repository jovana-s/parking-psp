using System.Net.Mail;
using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Security;
using Parking.Domain;

namespace Parking.Api.Features.Auth;

// The values are nullable because the client can leave them out of the request.
public sealed record RegisterCommand(string? Email, string? Password, string? FullName);

public sealed record RegisterResponse(Guid Id);

public sealed class RegisterHandler(ParkingDbContext db, IPasswordHasher hasher, TimeProvider clock)
{
    private const int MaxEmailLength = 255;
    private const int MaxFullNameLength = 200;

    public async Task<Result<RegisterResponse>> Handle(RegisterCommand command, CancellationToken ct)
    {
        var email = User.NormalizeEmail(command.Email);
        var fullName = command.FullName?.Trim() ?? string.Empty;
        var password = command.Password ?? string.Empty;

        if (!IsValidEmail(email))
        {
            return new Error(ErrorType.Validation, "email_invalid", "Enter a valid email address.");
        }

        if (password.Length is < User.MinPasswordLength or > User.MaxPasswordLength)
        {
            return new Error(ErrorType.Validation, "password_length",
                $"The password must have between {User.MinPasswordLength} and {User.MaxPasswordLength} characters.");
        }

        if (fullName.Length is 0 or > MaxFullNameLength)
        {
            return new Error(ErrorType.Validation, "full_name_invalid",
                $"Enter your full name (at most {MaxFullNameLength} characters).");
        }

        var now = clock.GetUtcNow();
        var user = new User
        {
            Id = Guid.CreateVersion7(now),
            Email = email,
            PasswordHash = hasher.Hash(password),
            FullName = fullName,
            CreatedAt = now.UtcDateTime,
            NotificationSetting = new NotificationSetting(),
        };
        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey())
        {
            // The unique index decides, so two simultaneous registrations cannot both succeed.
            return new Error(ErrorType.Conflict, "email_taken", "An account with this email already exists.");
        }

        return new RegisterResponse(user.Id);
    }

    // MailAddress also accepts "ana@example" and "Ana <ana@example.com>", which are not allowed here.
    private static bool IsValidEmail(string email) =>
        email.Length <= MaxEmailLength
        && MailAddress.TryCreate(email, out var parsed)
        && parsed.Address == email
        && parsed.Host.Contains('.')
        && !parsed.Host.EndsWith('.');
}
