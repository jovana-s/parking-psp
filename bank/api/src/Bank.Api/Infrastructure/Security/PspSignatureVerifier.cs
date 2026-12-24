using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;

namespace Bank.Api.Infrastructure.Security;

/// <summary>The PSP that signed a request, known only after the signature has been verified.</summary>
public sealed record VerifiedPsp(Guid PspClientId, string PspId, string KeyId);

/// <param name="Psp">Set when the signature is valid.</param>
/// <param name="FailureReason">Why the request was rejected. Only logged: the caller always gets the same answer.</param>
public sealed record SignatureCheck(VerifiedPsp? Psp, string? FailureReason)
{
    public static SignatureCheck Failed(string reason) => new(null, reason);
}

/// <summary>Checks that a request was signed by a PSP's active key, following the contract's verification steps.</summary>
public sealed class PspSignatureVerifier(BankDbContext db, SecretProtector protector, TimeProvider clock)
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

        var key = await db.PspClientKeys
            .AsNoTracking()
            .Where(k => k.KeyId == keyId)
            .Select(k => new { k.PspClientId, k.PspClient.PspId, PspStatus = k.PspClient.Status, k.SecretEncrypted, k.Status, k.ExpiresAt })
            .SingleOrDefaultAsync(ct);

        if (key is null)
        {
            return SignatureCheck.Failed("unknown_key");
        }

        if (key.Status != PspKeyStatus.Active || key.ExpiresAt <= clock.GetUtcNow().UtcDateTime)
        {
            return SignatureCheck.Failed("inactive_key");
        }

        if (key.PspStatus != PspStatus.Active)
        {
            return SignatureCheck.Failed("suspended_psp");
        }

        // A value that does not decrypt is a fault on the bank's side (e.g. a wrong master key), not the PSP's,
        // so the exception is not caught here and the request ends with 500.
        var secret = Convert.FromBase64String(protector.Unprotect(key.SecretEncrypted, SecretPurposes.PspKey(keyId)));

        var canonical = RequestSignature.CanonicalString(method, pathAndQuery, timestamp, body);
        return RequestSignature.Matches(secret, canonical, signature)
            ? new SignatureCheck(new VerifiedPsp(key.PspClientId, key.PspId, keyId), null)
            : SignatureCheck.Failed("invalid_signature");
    }
}
