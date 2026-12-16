namespace Parking.Api.Features.Auth;

/// <summary>Hashes passwords for storage and verifies them at login. Plain-text passwords are never stored.</summary>
public interface IPasswordHasher
{
    string Hash(string password);

    /// <summary>Returns false (never throws) for a wrong password or a malformed stored hash.</summary>
    bool Verify(string password, string passwordHash);
}
