using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;

namespace Psp.Api.Tests.Security;

public sealed class AmountSignerTests
{
    [Fact]
    public void After_a_rotation_of_the_master_key_old_signatures_stay_valid()
    {
        var transaction = NewTransaction();
        transaction.SetAmountHmac(Signer("v1", ("v1", TestKeys.MasterKey)).Sign(transaction));

        var rotated = Signer("v2", ("v1", TestKeys.MasterKey), ("v2", TestKeys.NextMasterKey));

        Assert.StartsWith("v1:", transaction.AmountHmac);
        Assert.True(rotated.IsUnchanged(transaction));
        Assert.StartsWith("v2:", rotated.Sign(transaction));
    }

    [Fact]
    public void A_signature_copied_from_another_transaction_is_not_valid()
    {
        var signer = Signer("v1", ("v1", TestKeys.MasterKey));
        var transaction = NewTransaction();
        transaction.SetAmountHmac(signer.Sign(NewTransaction()));

        Assert.False(signer.IsUnchanged(transaction));
    }

    private static Transaction NewTransaction()
    {
        var now = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        return Transaction.Create(Guid.NewGuid(), "order-1", 110m, "RSD", now, now.AddMinutes(10), "token", now);
    }

    private static AmountSigner Signer(string currentKeyId, params (string Id, string Key)[] keys) =>
        new(
            Options.Create(new SecretEncryptionOptions { CurrentKeyId = currentKeyId, Keys = keys.ToDictionary(k => k.Id, k => k.Key) }),
            NullLogger<AmountSigner>.Instance);
}
