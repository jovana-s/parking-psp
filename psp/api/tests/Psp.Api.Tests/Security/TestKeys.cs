using Microsoft.Extensions.Options;
using Psp.Api.Infrastructure.Security;

namespace Psp.Api.Tests.Security;

/// <summary>Made-up master keys, used only in tests.</summary>
public static class TestKeys
{
    public const string CurrentKeyId = "v1";

    // Bytes 0x40-0x5f.
    public const string MasterKey = "QEFCQ0RFRkdISUpLTE1OT1BRUlNUVVZXWFlaW1xdXl8=";

    // Bytes 0x60-0x7f.
    public const string NextMasterKey = "YGFiY2RlZmdoaWprbG1ub3BxcnN0dXZ3eHl6e3x9fn8=";

    // Bytes 0x00-0x1f, as in the contract with the bank.
    public const string BankSecret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

    // Bytes 0x20-0x3f.
    public const string BankCallbackSecret = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8=";

    public static SecretProtector Protector(string currentKeyId = CurrentKeyId, params (string Id, string Key)[] keys) =>
        new(Options.Create(new SecretEncryptionOptions
        {
            CurrentKeyId = currentKeyId,
            Keys = keys.Length == 0
                ? new Dictionary<string, string> { [CurrentKeyId] = MasterKey }
                : keys.ToDictionary(k => k.Id, k => k.Key),
        }));
}
