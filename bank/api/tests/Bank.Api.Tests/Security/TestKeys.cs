using Bank.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace Bank.Api.Tests.Security;

/// <summary>Made-up keys, used only in tests.</summary>
public static class TestKeys
{
    public const string CurrentKeyId = "v1";

    // Bytes 0x40-0x5f.
    public const string MasterKey = "QEFCQ0RFRkdISUpLTE1OT1BRUlNUVVZXWFlaW1xdXl8=";

    // Bytes 0x60-0x7f.
    public const string NextMasterKey = "YGFiY2RlZmdoaWprbG1ub3BxcnN0dXZ3eHl6e3x9fn8=";

    // Bytes 0x80-0x9f and 0xa0-0xbf.
    public const string PanHashKey = "gIGCg4SFhoeIiYqLjI2Oj5CRkpOUlZaXmJmam5ydnp8=";
    public const string CvvKey = "oKGio6SlpqeoqaqrrK2ur7CxsrO0tba3uLm6u7y9vr8=";

    public static CardSecurity CardSecurity() =>
        new(Options.Create(new CardSecurityOptions { PanHashKey = PanHashKey, CvvKey = CvvKey }));

    /// <summary>Settings without which the application does not start.</summary>
    public static void Configure(IWebHostBuilder host)
    {
        host.UseSetting("SecretEncryption:CurrentKeyId", CurrentKeyId);
        host.UseSetting($"SecretEncryption:Keys:{CurrentKeyId}", MasterKey);
        host.UseSetting("CardSecurity:PanHashKey", PanHashKey);
        host.UseSetting("CardSecurity:CvvKey", CvvKey);
        host.UseSetting("Jwt:Secret", "a-made-up-signing-key-for-tests-only");
    }

    public static SecretProtector Protector(string currentKeyId = CurrentKeyId, params (string Id, string Key)[] keys) =>
        new(Options.Create(new SecretEncryptionOptions
        {
            CurrentKeyId = currentKeyId,
            Keys = keys.Length == 0
                ? new Dictionary<string, string> { [CurrentKeyId] = MasterKey }
                : keys.ToDictionary(k => k.Id, k => k.Key),
        }));
}
