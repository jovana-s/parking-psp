using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Domain;
using static Psp.Api.Tests.Security.RequestSignatureTests;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Security;

/// <summary>Verifies merchant signatures against keys stored (encrypted) in a real database, using the contract's test vector.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MerchantSignatureTests(DatabaseFixture database) : IAsyncLifetime
{
    // The moment of the test vector's X-Timestamp (1797600600).
    private static readonly DateTimeOffset SignedAt = new(2026, 12, 18, 13, 30, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(SignedAt);
    private readonly string _keyId = $"test-{Guid.NewGuid():N}";
    private Guid _clientId;
    private WebApplication _app = null!;

    public async Task InitializeAsync()
    {
        _clientId = await AddMerchantWithKey(_keyId, ApiKeyStatus.Active);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["SecretEncryption:CurrentKeyId"] = TestKeys.CurrentKeyId,
            [$"SecretEncryption:Keys:{TestKeys.CurrentKeyId}"] = TestKeys.MasterKey,
        });
        builder.Services.AddDbContext<PspDbContext>(o => o.UseMySql(database.ConnectionString, new MySqlServerVersion(new Version(8, 0, 36))));
        builder.Services.AddSingleton<TimeProvider>(_clock);
        builder.Services.AddSecretEncryption(builder.Configuration);
        builder.Services.AddMerchantSignatureAuthentication();
        builder.Services.AddErrorHandling();

        _app = builder.Build();
        _app.UseErrorHandling();
        _app.UseAuthentication();
        _app.UseAuthorization();
        // Stands in for the real endpoint (step 5): returns who signed and what body it could still read.
        _app.MapPost(RequestPath, async (HttpContext context) =>
            $"{context.User.GetClientId()}|{await new StreamReader(context.Request.Body).ReadToEndAsync()}");
        await _app.StartAsync();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    [Fact]
    public async Task A_correctly_signed_request_identifies_the_merchant_and_the_endpoint_still_reads_the_body()
    {
        var response = await _app.GetTestClient().SendAsync(SignedRequest(Body, Signature));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"{_clientId}|{Body}", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_request_with_a_changed_amount_is_rejected_with_the_same_answer_as_any_other_failure()
    {
        // Signed for 110.00, sent with 1.00.
        var response = await _app.GetTestClient().SendAsync(SignedRequest(Body.Replace("110.00", "1.00"), Signature));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("\"code\":\"invalid_signature\"", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("valid", null)]
    [InlineData("changed body", "invalid_signature")]
    [InlineData("other secret", "invalid_signature")]
    [InlineData("no signature", "missing_headers")]
    [InlineData("6 minutes later", "timestamp_out_of_range")]
    [InlineData("6 minutes earlier", "timestamp_out_of_range")]
    [InlineData("unknown key", "unknown_key")]
    [InlineData("revoked key", "inactive_key")]
    public async Task The_verifier_checks_the_key_the_time_and_the_signature(string situation, string? expectedFailure)
    {
        var keyId = _keyId;
        var body = Body;
        var signature = Signature;
        var clock = _clock;
        switch (situation)
        {
            case "changed body": body = Body.Replace("RSD", "EUR"); break;
            case "other secret": signature = RequestSignature.Compute(new byte[32], RequestSignature.CanonicalString("POST", RequestPath, Timestamp, Encoding.UTF8.GetBytes(Body))); break;
            case "no signature": signature = ""; break;
            case "6 minutes later": _clock.Advance(TimeSpan.FromMinutes(6)); break;
            case "6 minutes earlier": clock = new FakeTimeProvider(SignedAt.AddMinutes(-6)); break;
            case "unknown key": keyId = "no-such-key"; break;
            case "revoked key": keyId = $"revoked-{Guid.NewGuid():N}"; await AddMerchantWithKey(keyId, ApiKeyStatus.Revoked); break;
        }

        await using var db = database.CreateContext();
        var verifier = new MerchantSignatureVerifier(db, TestKeys.Protector(), clock);

        var check = await verifier.Verify("POST", RequestPath, keyId, Timestamp, signature, Encoding.UTF8.GetBytes(body), CancellationToken.None);

        Assert.Equal(expectedFailure, check.FailureReason);
        Assert.Equal(expectedFailure is null ? _clientId : (Guid?)null, check.Merchant?.ClientId);
    }

    private HttpRequestMessage SignedRequest(string body, string signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, RequestPath) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add(RequestSignature.KeyIdHeader, _keyId);
        request.Headers.Add(RequestSignature.TimestampHeader, Timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, signature);
        return request;
    }

    private async Task<Guid> AddMerchantWithKey(string keyId, ApiKeyStatus status)
    {
        await using var db = database.CreateContext();
        var client = new Client
        {
            Id = Guid.NewGuid(),
            MerchantId = $"TEST-{Guid.NewGuid():N}"[..32],
            Name = "Test merchant",
            Status = ClientStatus.Active,
            SuccessUrl = "https://merchant.test/success",
            FailedUrl = "https://merchant.test/failed",
            ErrorUrl = "https://merchant.test/error",
            WebhookUrl = "https://merchant.test/webhook",
            WebhookSecretEncrypted = "not-used-here",
            CreatedAt = SignedAt.UtcDateTime,
        };
        client.ApiKeys.Add(new ClientApiKey
        {
            Id = Guid.NewGuid(),
            KeyId = keyId,
            SecretEncrypted = TestKeys.Protector().Protect(Secret, SecretPurposes.ApiKey(keyId)),
            Status = status,
            CreatedAt = SignedAt.UtcDateTime,
        });
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return client.Id;
    }
}
