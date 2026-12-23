using Bank.Api.Common;
using Bank.Api.Features.Registration;
using Bank.Api.Infrastructure.Security;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Registration;

[Collection(DatabaseCollection.Name)]
public sealed class RegistrationTests(DatabaseFixture database)
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.Zero));
    private readonly SecretProtector _protector = TestKeys.Protector();

    [Fact]
    public async Task The_bank_keeps_the_secrets_of_a_registered_psp_only_encrypted()
    {
        var pspId = NewId();

        var registered = (await RegisterPsp(pspId)).Value;

        await using var db = database.CreateContext();
        var psp = await db.PspClients.Include(p => p.Keys).SingleAsync(p => p.PspId == pspId);
        var key = Assert.Single(psp.Keys);

        Assert.Equal(registered.Key.KeyId, key.KeyId);
        Assert.NotEqual(registered.Key.Secret, registered.CallbackSecret);
        // Nothing readable is stored, but the bank can decrypt what it needs.
        Assert.DoesNotContain(registered.Key.Secret, key.SecretEncrypted);
        Assert.DoesNotContain(registered.CallbackSecret, psp.CallbackSecretEncrypted);
        Assert.Equal(registered.Key.Secret, _protector.Unprotect(key.SecretEncrypted, SecretPurposes.PspKey(key.KeyId)));
        Assert.Equal(registered.CallbackSecret, _protector.Unprotect(psp.CallbackSecretEncrypted, SecretPurposes.CallbackSecret(psp.Id)));
    }

    [Fact]
    public async Task A_registered_merchant_belongs_to_its_psp_and_has_its_own_empty_account()
    {
        var pspId = NewId();
        var merchantId = NewId();
        await RegisterPsp(pspId);

        var registered = (await RegisterMerchant(merchantId, pspId)).Value;

        await using var db = database.CreateContext();
        var merchant = await db.Merchants.Include(m => m.PspClient).Include(m => m.Account).SingleAsync(m => m.MerchantId == merchantId);
        Assert.Equal(pspId, merchant.PspClient.PspId);
        Assert.Equal(registered.AccountNumber, merchant.Account.AccountNumber);
        Assert.True(AccountNumber.IsValid(merchant.Account.AccountNumber));
        Assert.Equal((AccountType.Merchant, "RSD", 0m), (merchant.Account.AccountType, merchant.Account.Currency, merchant.Account.Balance));
    }

    [Fact]
    public async Task The_same_ID_can_be_registered_only_once()
    {
        var pspId = NewId();
        var merchantId = NewId();
        await RegisterPsp(pspId);
        await RegisterMerchant(merchantId, pspId);

        Assert.Equal("psp_exists", (await RegisterPsp(pspId)).Error?.Code);
        Assert.Equal("merchant_exists", (await RegisterMerchant(merchantId, pspId)).Error?.Code);
    }

    [Fact]
    public async Task Invalid_registrations_are_rejected()
    {
        var pspId = NewId();
        await RegisterPsp(pspId);

        Assert.Equal("invalid_psp_id", (await RegisterPsp("psp 1")).Error?.Code);
        Assert.Equal("invalid_url", (await RegisterPsp(NewId(), "javascript:alert(1)")).Error?.Code);
        Assert.Equal("invalid_url", (await RegisterPsp(NewId(), "/relative/callback")).Error?.Code);
        Assert.Equal("psp_not_found", (await RegisterMerchant(NewId(), NewId())).Error?.Code);
        Assert.Equal("currency_not_supported", (await RegisterMerchant(NewId(), pspId, "USD")).Error?.Code);
    }

    [Fact]
    public async Task A_psp_can_have_two_active_keys_during_a_rotation_but_not_a_third()
    {
        var pspId = NewId();
        var first = (await RegisterPsp(pspId)).Value.Key;

        var second = await IssueKey(pspId);
        var third = await IssueKey(pspId);

        Assert.NotEqual(first.KeyId, second.Value.KeyId);
        Assert.NotEqual(first.Secret, second.Value.Secret);
        Assert.Equal("too_many_active_keys", third.Error?.Code);
    }

    private async Task<Result<RegisteredPsp>> RegisterPsp(string pspId, string callbackUrl = "https://psp.test/callback")
    {
        await using var db = database.CreateContext();
        return await new RegisterPspHandler(db, _protector, _clock).Handle(
            new RegisterPspCommand(pspId, "Test PSP", callbackUrl, "https://psp.test/return"), CancellationToken.None);
    }

    private async Task<Result<RegisteredMerchant>> RegisterMerchant(string merchantId, string pspId, string currency = "RSD")
    {
        await using var db = database.CreateContext();
        return await new RegisterMerchantHandler(db, _clock).Handle(
            new RegisterMerchantCommand(merchantId, "Test merchant", pspId, currency), CancellationToken.None);
    }

    private async Task<Result<IssuedPspKey>> IssueKey(string pspId)
    {
        await using var db = database.CreateContext();
        return await new IssuePspKeyHandler(db, _protector, _clock).Handle(new IssuePspKeyCommand(pspId), CancellationToken.None);
    }

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
}
