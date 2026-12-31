using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.Extensions.Options;

namespace Bank.Api.Infrastructure.Audit;

/// <summary>
/// Computes the hash that links the lines of the audit log. It is an HMAC and not a plain SHA-256: whoever changes a line directly
/// in the database could compute plain hashes again for all the lines after it, but not without the key, which is not in the database.
/// </summary>
/// <remarks>
/// Stored format: <c>{keyId}:{Base64(HMAC-SHA256)}</c>. The key is derived from the master key with that ID. After a rotation the old
/// master key must stay configured as long as the lines signed with it are kept.
/// </remarks>
public sealed class AuditLogHasher(IOptions<SecretEncryptionOptions> options)
{
    private static readonly byte[] KeyPurpose = "bank:audit_log.hash"u8.ToArray();

    private readonly string _currentKeyId = options.Value.CurrentKeyId;
    private readonly Dictionary<string, byte[]> _keys = options.Value.Keys.ToDictionary(
        k => k.Key,
        k => HKDF.DeriveKey(HashAlgorithmName.SHA256, Convert.FromBase64String(k.Value), outputLength: 32, info: KeyPurpose));

    public string Hash(AuditLogEntry entry) => Hash(entry, _currentKeyId);

    /// <summary>False when the line was changed after it was written.</summary>
    public bool IsUnchanged(AuditLogEntry entry)
    {
        var keyId = entry.Hash.Split(':')[0];
        return _keys.ContainsKey(keyId)
            && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(Hash(entry, keyId)), Encoding.UTF8.GetBytes(entry.Hash));
    }

    private string Hash(AuditLogEntry entry, string keyId)
    {
        // A JSON array, because some values come from outside: no value can pretend to be the end of one field and the start of another.
        var content = JsonSerializer.SerializeToUtf8Bytes(new[]
        {
            entry.Id.ToString(CultureInfo.InvariantCulture),
            entry.OccurredAt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            entry.Actor,
            entry.Action.ToString(),
            entry.Target,
            entry.Succeeded ? "1" : "0",
            entry.Origin,
            entry.Details,
            entry.PreviousHash,
        });
        return $"{keyId}:{Convert.ToBase64String(HMACSHA256.HashData(_keys[keyId], content))}";
    }
}
