using BCrypt.Net;
using Parking.Api.Features.Auth;

namespace Parking.Api.Infrastructure.Security;

/// <summary>
/// BCrypt with a work factor of 12. The "enhanced" variant pre-hashes the password with SHA-384, which removes
/// bcrypt's 72-byte input limit (longer passwords are not silently truncated).
/// </summary>
public sealed class BcryptPasswordHasher : IPasswordHasher
{
    private const int WorkFactor = 12;

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        return BCrypt.Net.BCrypt.EnhancedHashPassword(password, WorkFactor);
    }

    public bool Verify(string password, string passwordHash)
    {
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
