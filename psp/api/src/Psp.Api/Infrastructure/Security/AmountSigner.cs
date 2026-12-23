using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Psp.Domain;

namespace Psp.Api.Infrastructure.Security;

/// <summary>
/// Signs what must never change after a transaction is opened, so that a change made directly in the database is found
/// before anything is charged (special case 1). The database alone is not enough to make a valid signature.
/// </summary>
/// <remarks>
/// Stored format: <c>{keyId}:{Base64(HMAC-SHA256)}</c>. The key is derived from the master key with that ID, so there is
/// no additional secret to keep, and yet the same key is never used both for encryption and for signatures.
/// The status is not covered: it changes, so it is protected by the state machine and confirmed by the payment service.
/// </remarks>
public sealed class AmountSigner(IOptions<SecretEncryptionOptions> options, ILogger<AmountSigner> logger)
{
    private static readonly byte[] KeyPurpose = "psp:transactions.amount_hmac"u8.ToArray();

    private readonly string _currentKeyId = options.Value.CurrentKeyId;
    private readonly Dictionary<string, byte[]> _keys = options.Value.Keys.ToDictionary(
        k => k.Key,
        k => HKDF.DeriveKey(HashAlgorithmName.SHA256, Convert.FromBase64String(k.Value), outputLength: 32, info: KeyPurpose));

    public string Sign(Transaction transaction) => Sign(transaction, _currentKeyId);

    /// <summary>False when the transaction was changed after it was signed. Nothing may be charged then.</summary>
    public bool IsUnchanged(Transaction transaction)
    {
        // The signature names its key, so transactions signed before a rotation of the master key stay valid.
        var keyId = transaction.AmountHmac.Split(':')[0];
        if (_keys.ContainsKey(keyId)
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Sign(transaction, keyId)),
                Encoding.UTF8.GetBytes(transaction.AmountHmac)))
        {
            return true;
        }

        logger.LogCritical("Transaction {TransactionId} does not match its signature: it was changed in the database", transaction.Id);
        return false;
    }

    private string Sign(Transaction transaction, string keyId)
    {
        // One value per line; none of them can contain a line break. The amount always has two decimals: 110 is "110.00".
        var content = string.Join('\n',
            transaction.Id.ToString(),
            transaction.ClientId.ToString(),
            transaction.MerchantOrderId,
            transaction.Amount.ToString("F2", CultureInfo.InvariantCulture),
            transaction.Currency,
            transaction.ExpiresAt.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));

        return $"{keyId}:{Convert.ToBase64String(HMACSHA256.HashData(_keys[keyId], Encoding.UTF8.GetBytes(content)))}";
    }
}
