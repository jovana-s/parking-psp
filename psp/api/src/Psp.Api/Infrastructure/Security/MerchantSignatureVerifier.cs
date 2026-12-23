using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Infrastructure.Security;

/// <summary>The merchant that signed a request, known only after the signature has been verified.</summary>
public sealed record VerifiedMerchant(Guid ClientId, string MerchantId, string KeyId);

/// <param name="Merchant">Set when the signature is valid.</param>
/// <param name="FailureReason">Why the request was rejected. Only logged: the caller always gets the same answer.</param>
public sealed record SignatureCheck(VerifiedMerchant? Merchant, string? FailureReason)
{
    public static SignatureCheck Failed(string reason) => new(null, reason);
}

/// <summary>Checks that a request was signed by a merchant's active key, following the contract's verification steps.</summary>
public sealed class MerchantSignatureVerifier(PspDbContext db, SecretProtector protector, TimeProvider clock)
{
    private const int MaxKeyIdLength = 64;

    public async Task<SignatureCheck> Verify(
        string method,
        string pathAndQuery,
        string? keyId,
        string? timestamp,
        string? signature,
        byte[] body,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(keyId) || keyId.Length > MaxKeyIdLength
            || string.IsNullOrEmpty(timestamp) || string.IsNullOrEmpty(signature))
        {
            return SignatureCheck.Failed("missing_headers");
        }

        // The cheap checks come before the database: an old or malformed request costs no query.
        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || Math.Abs(clock.GetUtcNow().ToUnixTimeSeconds() - seconds) > RequestSignature.AllowedClockDifference.TotalSeconds)
        {
            return SignatureCheck.Failed("timestamp_out_of_range");
        }

        var key = await db.ClientApiKeys
            .AsNoTracking()
            .Where(k => k.KeyId == keyId)
            .Select(k => new { k.ClientId, k.Client.MerchantId, k.SecretEncrypted, k.Status, k.ExpiresAt })
            .SingleOrDefaultAsync(ct);

        if (key is null)
        {
            return SignatureCheck.Failed("unknown_key");
        }

        if (key.Status != ApiKeyStatus.Active || key.ExpiresAt <= clock.GetUtcNow().UtcDateTime)
        {
            return SignatureCheck.Failed("inactive_key");
        }

        // A value that does not decrypt is a fault on the PSP's side (e.g. a wrong master key), not the merchant's,
        // so the exception is not caught here and the request ends with 500.
        var secret = Convert.FromBase64String(protector.Unprotect(key.SecretEncrypted, SecretPurposes.ApiKey(keyId)));

        var canonical = RequestSignature.CanonicalString(method, pathAndQuery, timestamp, body);
        return RequestSignature.Matches(secret, canonical, signature)
            ? new SignatureCheck(new VerifiedMerchant(key.ClientId, key.MerchantId, keyId), null)
            : SignatureCheck.Failed("invalid_signature");
    }
}
