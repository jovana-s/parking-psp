namespace Parking.Api.Infrastructure.Security;

/// <summary>Hashes passwords for storage and verifies them at login. Plain-text passwords are never stored.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>
    /// Returns false (never throws) for a wrong password or a malformed stored hash.
    /// Pass null when the user does not exist: the result is false, but it takes the same time as a wrong password.
    /// </summary>
    bool Verify(string password, string? passwordHash);
}
