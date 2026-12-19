using System.Security.Cryptography;
using Psp.Api.Infrastructure.Security;

namespace Psp.Api.Tests.Security;

public sealed class SecretProtectorTests
{
    private const string Secret = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8=";
    private static readonly string Purpose = SecretPurposes.ApiKey("parking-key-1");

    [Fact]
    public void A_secret_is_stored_encrypted_and_can_be_read_back()
    {
        var protector = TestKeys.Protector();

        var first = protector.Protect(Secret, Purpose);
        var second = protector.Protect(Secret, Purpose);

        Assert.StartsWith("v1:", first);
        Assert.DoesNotContain(Secret, first);
        // A new random nonce every time: equal secrets cannot be recognised in the database.
        Assert.NotEqual(first, second);
        Assert.Equal(Secret, protector.Unprotect(first, Purpose));
        Assert.Equal(Secret, protector.Unprotect(second, Purpose));
    }

    [Fact]
    public void A_value_changed_in_the_database_or_copied_to_another_row_does_not_decrypt()
    {
        var protector = TestKeys.Protector();
        var stored = protector.Protect(Secret, Purpose);

        var bytes = Convert.FromBase64String(stored["v1:".Length..]);
        bytes[^1] ^= 0x01;
        var changed = "v1:" + Convert.ToBase64String(bytes);

        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(changed, Purpose));
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect(stored, SecretPurposes.ApiKey("other-merchant-key")));
    }

    [Fact]
    public void After_a_key_rotation_old_values_can_still_be_read()
    {
        var before = TestKeys.Protector();
        var oldValue = before.Protect(Secret, Purpose);

        var after = TestKeys.Protector("v2", ("v1", TestKeys.MasterKey), ("v2", TestKeys.NextMasterKey));
        var newValue = after.Protect(Secret, Purpose);

        Assert.StartsWith("v2:", newValue);
        Assert.Equal(Secret, after.Unprotect(oldValue, Purpose));
        Assert.Equal(Secret, after.Unprotect(newValue, Purpose));
        // A value made with a key the instance does not have cannot be read.
        Assert.ThrowsAny<CryptographicException>(() => before.Unprotect(newValue, Purpose));
    }
}
