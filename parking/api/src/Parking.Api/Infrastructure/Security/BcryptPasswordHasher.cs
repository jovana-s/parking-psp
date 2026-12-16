using BCrypt.Net;

namespace Parking.Api.Infrastructure.Security;

/// <summary>
/// BCrypt with a work factor of 12. The "enhanced" variant pre-hashes the password with SHA-384, which removes
/// bcrypt's 72-byte input limit (longer passwords are not silently truncated).
/// </summary>
public sealed class BcryptPasswordHasher : IPasswordHasher
{
    private const int WorkFactor = 12;

    // Hash of a random password, checked when the user does not exist.
    private static readonly string UnknownUserHash =
        BCrypt.Net.BCrypt.EnhancedHashPassword(Guid.NewGuid().ToString(), WorkFactor);

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        return BCrypt.Net.BCrypt.EnhancedHashPassword(password, WorkFactor);
    }

    public bool Verify(string password, string? passwordHash)
    {
        passwordHash ??= UnknownUserHash;

        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(passwordHash))
        {
            return false;
        }

        try
        {
            return BCrypt.Net.BCrypt.EnhancedVerify(password, passwordHash);
        }
        catch (SaltParseException)
        {
            return false;
        }
    }
}
