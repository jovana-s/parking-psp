using BCrypt.Net;

namespace Bank.Api.Infrastructure.Security;

/// <summary>
/// BCrypt with a work factor of 12. The "enhanced" variant pre-hashes the password with SHA-384, which removes
/// bcrypt's 72-byte input limit (longer passwords are not silently truncated).
/// </summary>
public sealed class CustomerPasswordHasher
{
    private const int WorkFactor = 12;

    // Hash of a random password, checked when the customer does not exist.
    private static readonly string UnknownCustomerHash =
        BCrypt.Net.BCrypt.EnhancedHashPassword(Guid.NewGuid().ToString(), WorkFactor);

    public string Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        return BCrypt.Net.BCrypt.EnhancedHashPassword(password, WorkFactor);
    }

    /// <param name="passwordHash">Null when the customer does not exist: the result is false, but it takes the same time as a wrong password.</param>
    public bool Verify(string password, string? passwordHash)
    {
        passwordHash ??= UnknownCustomerHash;
        if (string.IsNullOrEmpty(password) || passwordHash.Length == 0)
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
