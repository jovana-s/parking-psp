using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;

namespace Psp.Api.Infrastructure.Security;

/// <summary>
/// Encrypts the secrets the PSP keeps in its database (merchants' API keys, webhook secrets, plugin settings)
/// with AES-256-GCM. They are encrypted and not hashed, because the PSP needs the original value to compute signatures.
/// </summary>
/// <remarks>
/// Stored format: <c>{keyId}:{Base64(nonce | ciphertext | tag)}</c>. The key ID tells which master key to use,
/// so the master key can be rotated while old values can still be read. GCM also authenticates the value: a value
/// changed in the database fails to decrypt instead of returning a wrong secret.
/// </remarks>
public sealed class SecretProtector
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    private readonly string _currentKeyId;
    private readonly Dictionary<string, byte[]> _keys;

    public SecretProtector(IOptions<SecretEncryptionOptions> options)
    {
        _currentKeyId = options.Value.CurrentKeyId;
        _keys = options.Value.Keys.ToDictionary(k => k.Key, k => Convert.FromBase64String(k.Value));
    }

    /// <param name="purpose">
    /// Where the value is stored, e.g. <see cref="SecretPurposes.ApiKey"/>. It is authenticated together with the value,
    /// so a value copied to another row (e.g. another merchant's key) does not decrypt.
    /// </param>
    public string Protect(string plaintext, string purpose)
    {
        var plain = Encoding.UTF8.GetBytes(plaintext);
        var output = new byte[NonceSize + plain.Length + TagSize];
        var nonce = output.AsSpan(0, NonceSize);
        // A new random nonce for every value: the same secret never gives the same ciphertext.
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(_keys[_currentKeyId], TagSize);
        aes.Encrypt(
            nonce,
            plain,
            output.AsSpan(NonceSize, plain.Length),
            output.AsSpan(NonceSize + plain.Length, TagSize),
            Encoding.UTF8.GetBytes(purpose));

        return $"{_currentKeyId}:{Convert.ToBase64String(output)}";
    }

    /// <exception cref="CryptographicException">The value is damaged or changed, or was protected for another purpose or with an unknown key.</exception>
    public string Unprotect(string protectedValue, string purpose)
    {
        var separator = protectedValue.IndexOf(':');
        if (separator <= 0)
        {
            throw new CryptographicException("The protected value has no key ID.");
        }

        var keyId = protectedValue[..separator];
        if (!_keys.TryGetValue(keyId, out var key))
        {
            throw new CryptographicException($"The protected value uses the unknown key '{keyId}'.");
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(protectedValue[(separator + 1)..]);
        }
        catch (FormatException exception)
        {
            throw new CryptographicException("The protected value is not valid Base64.", exception);
        }

        if (data.Length < NonceSize + TagSize)
        {
            throw new CryptographicException("The protected value is too short.");
        }

        var plain = new byte[data.Length - NonceSize - TagSize];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(
            data.AsSpan(0, NonceSize),
            data.AsSpan(NonceSize, plain.Length),
            data.AsSpan(NonceSize + plain.Length, TagSize),
            plain,
            Encoding.UTF8.GetBytes(purpose));

        return Encoding.UTF8.GetString(plain);
    }
}

/// <summary>Purposes for <see cref="SecretProtector"/>: each binds an encrypted value to the row it belongs to.</summary>
public static class SecretPurposes
{
    public static string ApiKey(string keyId) => $"client_api_keys:{keyId}";

    public static string WebhookSecret(Guid clientId) => $"clients.webhook_secret:{clientId}";

    public static string PaymentMethodConfig(Guid clientId, Guid paymentMethodId) => $"client_payment_methods:{clientId}:{paymentMethodId}";
}

public static class SecretEncryptionExtensions
{
    public static IServiceCollection AddSecretEncryption(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SecretEncryptionOptions>()
            .Bind(configuration.GetSection(SecretEncryptionOptions.SectionName))
            .Validate(
                options => options.IsValid(),
                "SecretEncryption is not configured: CurrentKeyId must name one of SecretEncryption:Keys, and every key must be "
                + "32 random bytes in Base64 (set SecretEncryption__Keys__<id> as an environment variable or use user-secrets).")
            .ValidateOnStart();

        services.AddSingleton<SecretProtector>();
        services.AddSingleton<AmountSigner>();
        return services;
    }
}
