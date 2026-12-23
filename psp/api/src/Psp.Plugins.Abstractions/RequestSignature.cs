using System.Security.Cryptography;
using System.Text;

namespace Psp.Plugins.Abstractions;

/// <summary>
/// HMAC-SHA256 request signatures, as defined in the API contracts with merchants and with the bank.
/// This is the one implementation of the PSP, used by the core and by the plug-ins; the contracts' test vectors prove it
/// computes the same as the other side.
/// </summary>
public static class RequestSignature
{
    public const string KeyIdHeader = "X-Key-Id";
    public const string TimestampHeader = "X-Timestamp";
    public const string SignatureHeader = "X-Signature";

    /// <summary>Requests signed further than this from the receiver's clock are rejected, which limits replaying a captured request.</summary>
    public static readonly TimeSpan AllowedClockDifference = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Four lines joined by \n, without a trailing newline: method, path with query exactly as sent,
    /// the X-Timestamp value and the lowercase hex SHA-256 of the exact body bytes.
    /// </summary>
    public static string CanonicalString(string method, string pathAndQuery, string timestamp, ReadOnlySpan<byte> body) =>
        $"{method.ToUpperInvariant()}\n{pathAndQuery}\n{timestamp}\n{Convert.ToHexStringLower(SHA256.HashData(body))}";

    /// <param name="secret">The decoded secret bytes, not the text of its Base64 form.</param>
    /// <returns>The value of the X-Signature header (Base64).</returns>
    public static string Compute(byte[] secret, string canonicalString) =>
        Convert.ToBase64String(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(canonicalString)));

    /// <summary>Compares in constant time, so the response time does not reveal how many bytes matched.</summary>
    public static bool Matches(byte[] secret, string canonicalString, string signature)
    {
        var received = new byte[HMACSHA256.HashSizeInBytes];
        if (!Convert.TryFromBase64String(signature, received, out var length) || length != HMACSHA256.HashSizeInBytes)
        {
            return false;
        }

        var expected = HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(canonicalString));
        return CryptographicOperations.FixedTimeEquals(expected, received);
    }
}
