using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Parking.Api.Infrastructure.Psp;

/// <summary>
/// Signs requests to the PSP and checks the PSP's signatures, as the merchant–PSP API contract requires. This is the parking system's own
/// implementation: the PSP has its own, and both must give the contract's test vector exactly.
/// </summary>
public static class RequestSigner
{
    public const string KeyIdHeader = "X-Key-Id";
    public const string TimestampHeader = "X-Timestamp";
    public const string SignatureHeader = "X-Signature";

    /// <summary>METHOD, path with query, Unix time in seconds and the SHA-256 of the body (hex), one per line.</summary>
    public static string CanonicalString(string method, string pathAndQuery, string timestamp, ReadOnlySpan<byte> body) =>
        string.Join('\n', method.ToUpperInvariant(), pathAndQuery, timestamp, Convert.ToHexStringLower(SHA256.HashData(body)));

    /// <summary>HMAC-SHA256 of the canonical string with the secret, as Base64.</summary>
    public static string Sign(byte[] secret, string canonicalString) =>
        Convert.ToBase64String(HMACSHA256.HashData(secret, Encoding.UTF8.GetBytes(canonicalString)));

    /// <summary>Compares in constant time, so the response time does not reveal how many bytes matched.</summary>
    public static bool Matches(byte[] secret, string canonicalString, string signature) =>
        CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(Sign(secret, canonicalString)), Encoding.UTF8.GetBytes(signature));

    public static string UnixTimestamp(DateTimeOffset now) => now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
}
