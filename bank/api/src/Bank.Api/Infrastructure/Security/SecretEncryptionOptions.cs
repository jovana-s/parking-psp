namespace Bank.Api.Infrastructure.Security;

/// <summary>
/// Master keys that encrypt the secrets stored in the database (configuration section "SecretEncryption").
/// The keys must never be committed: they come from user-secrets or environment variables.
/// </summary>
public sealed class SecretEncryptionOptions
{
    public const string SectionName = "SecretEncryption";

    /// <summary>The key that encrypts new values, e.g. "v1".</summary>
    public string CurrentKeyId { get; set; } = string.Empty;

    /// <summary>
    /// Every key that may still be needed for decryption, by ID. Each is 32 random bytes written as Base64.
    /// After a rotation the old key stays here until all values are encrypted with the new one.
    /// </summary>
    public Dictionary<string, string> Keys { get; set; } = [];

    internal const int KeySizeBytes = 32;

    internal static bool IsValidKey(string? base64)
    {
        var buffer = new byte[KeySizeBytes + 1];
        return base64 is not null
            && Convert.TryFromBase64String(base64, buffer, out var length)
            && length == KeySizeBytes;
    }

    internal bool IsValid() =>
        !string.IsNullOrWhiteSpace(CurrentKeyId)
        && Keys.ContainsKey(CurrentKeyId)
        && Keys.All(k => k.Key.Length > 0 && !k.Key.Contains(':') && IsValidKey(k.Value));
}
