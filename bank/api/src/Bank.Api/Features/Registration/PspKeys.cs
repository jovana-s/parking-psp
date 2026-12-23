using System.Security.Cryptography;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;

namespace Bank.Api.Features.Registration;

/// <summary>
/// A key issued to a PSP. The secret is returned only here, once: the bank keeps it only encrypted,
/// so it can never be shown again. A PSP that loses it gets a new key.
/// </summary>
public sealed record IssuedPspKey(string KeyId, string Secret);

internal static class PspKeys
{
    private const int SecretSizeBytes = 32;

    /// <summary>At most two active keys per PSP: the current one and, during a rotation, the next one.</summary>
    public const int MaxActivePerPsp = 2;

    public static (PspClientKey Key, IssuedPspKey Issued) Create(Guid pspClientId, string pspId, SecretProtector protector, DateTime now)
    {
        // The key ID is not secret (it is sent with every request); the random part only keeps it unique.
        var keyId = $"{pspId.ToLowerInvariant()}-{RandomNumberGenerator.GetHexString(8, lowercase: true)}";
        var secret = NewSecret();

        var key = new PspClientKey
        {
            Id = Guid.CreateVersion7(now),
            PspClientId = pspClientId,
            KeyId = keyId,
            SecretEncrypted = protector.Protect(secret, SecretPurposes.PspKey(keyId)),
            Status = PspKeyStatus.Active,
            CreatedAt = now,
        };
        return (key, new IssuedPspKey(keyId, secret));
    }

    /// <summary>32 random bytes from a cryptographically secure generator, written as Base64.</summary>
    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(SecretSizeBytes));
}
