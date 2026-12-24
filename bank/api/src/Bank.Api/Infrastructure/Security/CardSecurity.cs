using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Bank.Domain;
using Microsoft.Extensions.Options;

namespace Bank.Api.Infrastructure.Security;

/// <summary>
/// Keys for card data (configuration section "CardSecurity"), each 32 random bytes written as Base64.
/// They are separate from the master key, because they cannot be rotated with it: a new CVV key would change the
/// CVV already printed on the customers' cards.
/// </summary>
public sealed class CardSecurityOptions
{
    public const string SectionName = "CardSecurity";

    public string PanHashKey { get; set; } = string.Empty;

    public string CvvKey { get; set; } = string.Empty;

    internal bool IsValid() =>
        SecretEncryptionOptions.IsValidKey(PanHashKey) && SecretEncryptionOptions.IsValidKey(CvvKey) && PanHashKey != CvvKey;
}

/// <summary>Finds cards by a hash of the number, and checks the CVV without ever storing it.</summary>
public sealed class CardSecurity(IOptions<CardSecurityOptions> options)
{
    private readonly byte[] _panHashKey = Convert.FromBase64String(options.Value.PanHashKey);
    private readonly byte[] _cvvKey = Convert.FromBase64String(options.Value.CvvKey);

    /// <summary>
    /// HMAC-SHA256 of the card number. A plain SHA-256 would not protect it: with the known prefix, last digits and
    /// check digit few combinations remain, and whoever steals the database could try them all. Without the key they cannot.
    /// </summary>
    public string HashPan(string pan) => Convert.ToHexStringLower(HMACSHA256.HashData(_panHashKey, Encoding.ASCII.GetBytes(pan)));

    /// <summary>The CVV follows from the number, the expiry date and the secret key, like at real card issuers.</summary>
    public string ComputeCvv(string pan, CardExpiry expiry)
    {
        var hash = HMACSHA256.HashData(_cvvKey, Encoding.ASCII.GetBytes($"{pan}|{expiry}"));
        return (BinaryPrimitives.ReadUInt32BigEndian(hash) % 1000).ToString("D3");
    }

    public bool IsCvvCorrect(string pan, CardExpiry expiry, string cvv) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(ComputeCvv(pan, expiry)), Encoding.UTF8.GetBytes(cvv));
}

public static class CardSecurityExtensions
{
    public static IServiceCollection AddCardSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<CardSecurityOptions>()
            .Bind(configuration.GetSection(CardSecurityOptions.SectionName))
            .Validate(
                options => options.IsValid(),
                "CardSecurity is not configured: PanHashKey and CvvKey must be two different keys of 32 random bytes in Base64 "
                + "(set CardSecurity__PanHashKey and CardSecurity__CvvKey as environment variables or use user-secrets).")
            .ValidateOnStart();

        services.AddSingleton<CardSecurity>();
        return services;
    }
}
