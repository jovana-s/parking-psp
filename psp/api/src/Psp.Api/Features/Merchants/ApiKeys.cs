using System.Security.Cryptography;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;

namespace Psp.Api.Features.Merchants;

/// <summary>
/// A key issued to a merchant. The secret is returned only here, once: the PSP keeps it only encrypted,
/// so it can never be shown again. A merchant that loses it gets a new key.
/// </summary>
public sealed record IssuedApiKey(string KeyId, string Secret);

internal static class ApiKeys
{
    private const int SecretSizeBytes = 32;

    /// <summary>At most two active keys per merchant: the current one and, during a rotation, the next one.</summary>
    public const int MaxActivePerMerchant = 2;

    public static (ClientApiKey Key, IssuedApiKey Issued) Create(Guid clientId, string merchantId, SecretProtector protector, DateTime now)
    {
        // The key ID is not secret (it is sent with every request); the random part only keeps it unique.
        var keyId = $"{merchantId.ToLowerInvariant()}-{RandomNumberGenerator.GetHexString(8, lowercase: true)}";
        var secret = NewSecret();

        var key = new ClientApiKey
        {
            Id = Guid.CreateVersion7(now),
            ClientId = clientId,
            KeyId = keyId,
            SecretEncrypted = protector.Protect(secret, SecretPurposes.ApiKey(keyId)),
            Status = ApiKeyStatus.Active,
            CreatedAt = now,
        };
        return (key, new IssuedApiKey(keyId, secret));
    }

    /// <summary>32 random bytes from a cryptographically secure generator, written as Base64.</summary>
    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretSizeBytes));
}
