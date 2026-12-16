using Parking.Domain;

namespace Parking.Api.Infrastructure.Security;

/// <summary>A signed access token and the moment it stops being valid (UTC).</summary>
public sealed record AccessToken(string Value, DateTime ExpiresAtUtc);

public interface ITokenService
{
    AccessToken Issue(User user);
}
