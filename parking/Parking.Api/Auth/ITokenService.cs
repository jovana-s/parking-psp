using Parking.Api.Domain;

namespace Parking.Api.Auth;

/// <summary>A signed access token and the moment it stops being valid (UTC).</summary>
public sealed record AccessToken(string Value, DateTime ExpiresAtUtc);

public interface ITokenService
{
    AccessToken Issue(User user);
}
