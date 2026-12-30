using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Common;
using Psp.Api.Features.Merchants;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Merchants;

[Collection(DatabaseCollection.Name)]
public sealed class MerchantOnboardingTests(DatabaseFixture database)
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
    private readonly SecretProtector _protector = TestKeys.Protector();

    [Fact]
    public async Task A_registered_merchant_can_sign_requests_and_the_psp_keeps_its_secrets_only_encrypted()
    {
        var merchantId = NewMerchantId();

        var registered = (await Register(merchantId)).Value;

        await using var db = database.CreateContext();
        var client = await db.Clients.Include(c => c.ApiKeys).Include(c => c.PaymentMethods).SingleAsync(c => c.MerchantId == merchantId);
        var key = Assert.Single(client.ApiKeys);
        var subscription = Assert.Single(client.PaymentMethods);

        // Nothing readable is stored, but the PSP can decrypt what it needs.
        Assert.Equal(registered.ApiKey.KeyId, key.KeyId);
        Assert.DoesNotContain(registered.ApiKey.Secret, key.SecretEncrypted);
        Assert.DoesNotContain(registered.WebhookSecret, client.WebhookSecretEncrypted);
        Assert.Equal(registered.WebhookSecret, _protector.Unprotect(client.WebhookSecretEncrypted, SecretPurposes.WebhookSecret(client.Id)));
        Assert.Equal("""{"bankMerchantId":"BANK-MERCH-001"}""",
            _protector.Unprotect(subscription.ConfigEncrypted, SecretPurposes.PaymentMethodConfig(client.Id, subscription.PaymentMethodId)));

        // The secret handed to the merchant is the one the PSP verifies with.
        Assert.Equal(client.Id, (await VerifySignedWith(registered.ApiKey)).Merchant?.ClientId);
    }

    [Fact]
    public async Task A_merchant_ID_can_be_registered_only_once()
    {
        var merchantId = NewMerchantId();
        await Register(merchantId);

        var second = await Register(merchantId);

        Assert.Equal("merchant_exists", second.Error?.Code);
    }

    [Theory]
    [InlineData("PAYPAL", "https://merchant.test/success", "unknown_payment_method")]
    [InlineData("CARD", "javascript:alert(1)", "invalid_url")]
    [InlineData("CARD", "/relative/success", "invalid_url")]
    public async Task Invalid_registrations_are_rejected(string paymentMethod, string successUrl, string expectedCode)
    {
        var result = await Register(NewMerchantId(), paymentMethod, successUrl);

        Assert.Equal(expectedCode, result.Error?.Code);
    }

    [Fact]
    public async Task A_registered_merchant_can_add_a_payment_method_once()
    {
        var merchantId = NewMerchantId();
        await Register(merchantId);

        Assert.True((await AddMethod(merchantId, "QR_IPS")).IsSuccess);
        Assert.Equal("already_subscribed", (await AddMethod(merchantId, "QR_IPS")).Error?.Code);
        Assert.Equal("unknown_payment_method", (await AddMethod(merchantId, "PAYPAL")).Error?.Code);
        Assert.Equal("merchant_not_found", (await AddMethod(NewMerchantId(), "QR_IPS")).Error?.Code);

        await using var db = database.CreateContext();
        var client = await db.Clients.Include(c => c.PaymentMethods).ThenInclude(m => m.PaymentMethod).SingleAsync(c => c.MerchantId == merchantId);
        Assert.Equal(["CARD", "QR_IPS"], client.PaymentMethods.Where(m => m.Active).Select(m => m.PaymentMethod.Code).Order());
        var added = client.PaymentMethods.Single(m => m.PaymentMethod.Code == "QR_IPS");
        Assert.Equal("""{"bankMerchantId":"BANK-MERCH-001"}""",
            _protector.Unprotect(added.ConfigEncrypted, SecretPurposes.PaymentMethodConfig(client.Id, added.PaymentMethodId)));
    }

    [Fact]
    public async Task During_a_rotation_both_keys_work_and_a_third_active_key_is_refused()
    {
        var merchantId = NewMerchantId();
        var first = (await Register(merchantId)).Value.ApiKey;

        var second = await IssueKey(merchantId);
        var third = await IssueKey(merchantId);

        Assert.NotEqual(first.KeyId, second.Value.KeyId);
        Assert.Null((await VerifySignedWith(first)).FailureReason);
        Assert.Null((await VerifySignedWith(second.Value)).FailureReason);
        Assert.Equal("too_many_active_keys", third.Error?.Code);
    }

    private async Task<Result<RegisteredMerchant>> Register(string merchantId, string paymentMethod = "CARD", string successUrl = "https://merchant.test/success")
    {
        await using var db = database.CreateContext();
        return await new RegisterMerchantHandler(db, _protector, _clock).Handle(
            new RegisterMerchantCommand(
                merchantId, "Test merchant", successUrl, "https://merchant.test/failed", "https://merchant.test/error",
                "https://merchant.test/webhook", [new PaymentMethodSubscription(paymentMethod, """{"bankMerchantId":"BANK-MERCH-001"}""")]),
            CancellationToken.None);
    }

    private async Task<Result<string>> AddMethod(string merchantId, string code)
    {
        await using var db = database.CreateContext();
        return await new AddPaymentMethodHandler(db, _protector, _clock).Handle(
            new AddPaymentMethodCommand(merchantId, new PaymentMethodSubscription(code, """{"bankMerchantId":"BANK-MERCH-001"}""")),
            CancellationToken.None);
    }

    private async Task<Result<IssuedApiKey>> IssueKey(string merchantId)
    {
        await using var db = database.CreateContext();
        return await new IssueApiKeyHandler(db, _protector, _clock).Handle(new IssueApiKeyCommand(merchantId), CancellationToken.None);
    }

    /// <summary>Signs a request the way the merchant will, and lets the PSP verify it.</summary>
    private async Task<SignatureCheck> VerifySignedWith(IssuedApiKey key)
    {
        var body = Encoding.UTF8.GetBytes("""{"merchantOrderId":"order-1"}""");
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        var signature = RequestSignature.Compute(
            Convert.FromBase64String(key.Secret),
            RequestSignature.CanonicalString("POST", "/api/v1/transactions", timestamp, body));

        await using var db = database.CreateContext();
        return await new MerchantSignatureVerifier(db, _protector, _clock)
            .Verify("POST", "/api/v1/transactions", key.KeyId, timestamp, signature, body, CancellationToken.None);
    }

    private static string NewMerchantId() => $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
}
