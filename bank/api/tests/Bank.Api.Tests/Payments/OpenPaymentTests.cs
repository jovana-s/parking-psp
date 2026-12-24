using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Bank.Api.Features.Registration;
using Bank.Api.Infrastructure.Security;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Payments;

/// <summary>Runs the whole application: a registered PSP signs real requests, as in the contract.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class OpenPaymentTests(DatabaseFixture database) : IAsyncLifetime
{
    private const string RequestPath = "/api/v1/payments";
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 10, 0, 0, 123, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private string _pspId = null!;
    private IssuedPspKey _key = null!;
    private string _merchantId = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            host.UseSetting("SecretEncryption:CurrentKeyId", TestKeys.CurrentKeyId);
            host.UseSetting($"SecretEncryption:Keys:{TestKeys.CurrentKeyId}", TestKeys.MasterKey);
            host.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(_clock));
        });
        _client = _factory.CreateClient();
        (_pspId, _key, _merchantId) = await RegisterPspWithMerchant();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Opening_a_payment_saves_it_and_returns_an_unguessable_address()
    {
        var response = await Send(Body());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var paymentId = body.GetProperty("paymentId").GetString()!;
        Assert.Equal(22, paymentId.Length);
        Assert.Equal($"http://localhost:5103/pay/{paymentId}", body.GetProperty("paymentUrl").GetString());

        await using var db = database.CreateContext();
        var payment = await db.PaymentRequests.SingleAsync(p => p.PaymentId == paymentId);
        Assert.Equal((110.00m, "RSD", PayMethod.Card, PaymentRequestStatus.Created), (payment.Amount, payment.Currency, payment.PayMethod, payment.Status));
        Assert.Equal(Now.UtcDateTime, payment.PspTimestamp);
    }

    [Fact]
    public async Task A_repeated_request_returns_the_same_payment_and_a_changed_one_is_a_conflict()
    {
        var first = await Send(Body());

        // The PSP repeats the request a little later, with a new signature time but the same STAN and timestamp.
        _clock.Advance(TimeSpan.FromSeconds(30));
        var again = await Send(Body());
        var changed = await Send(Body(amount: 1.00m));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(await PaymentId(first), await PaymentId(again));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("stan_conflict", await Code(changed));
    }

    [Fact]
    public async Task Simultaneous_identical_requests_open_only_one_payment()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Send(Body())));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode));
        Assert.Single((await Task.WhenAll(responses.Select(PaymentId))).Distinct());
    }

    [Fact]
    public async Task A_psp_cannot_open_a_payment_for_a_merchant_of_another_psp()
    {
        var other = await RegisterPspWithMerchant();

        var response = await Send(Body(merchantId: other.MerchantId));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("unknown_merchant", await Code(response));
    }

    [Theory]
    [InlineData("12345", 110.00, "RSD", "CARD", 10, HttpStatusCode.BadRequest, "invalid_request")]
    [InlineData("000001", 110.001, "RSD", "CARD", 10, HttpStatusCode.BadRequest, "invalid_request")]
    [InlineData("000001", 110.00, "RSD", "PAYPAL", 10, HttpStatusCode.BadRequest, "invalid_request")]
    [InlineData("000001", 110.00, "USD", "CARD", 10, (HttpStatusCode)422, "currency_not_supported")]
    [InlineData("000001", 110.00, "RSD", "CARD", -1, (HttpStatusCode)422, "deadline_passed")]
    [InlineData("000001", 110.00, "RSD", "CARD", 61, (HttpStatusCode)422, "deadline_passed")]
    public async Task Invalid_requests_are_rejected(
        string stan, double amount, string currency, string paymentMethod, int minutesToDeadline, HttpStatusCode expectedStatus, string expectedCode)
    {
        var response = await Send(Body(stan, (decimal)amount, currency, paymentMethod, minutesToDeadline));

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(expectedCode, await Code(response));
    }

    [Theory]
    [InlineData("changed amount")]
    [InlineData("other secret")]
    [InlineData("no signature")]
    [InlineData("6 minutes old")]
    [InlineData("unknown key")]
    [InlineData("revoked key")]
    [InlineData("suspended psp")]
    public async Task A_request_that_is_not_correctly_signed_opens_nothing_and_always_gets_the_same_answer(string situation)
    {
        var key = _key;
        var request = Signed(Body(), key);
        switch (situation)
        {
            case "changed amount": request.Content = JsonBody(Body(amount: 1.00m)); break;
            case "other secret": request = Signed(Body(), key with { Secret = TestKeys.NextMasterKey }); break;
            case "no signature": request.Headers.Remove(RequestSignature.SignatureHeader); break;
            case "6 minutes old": _clock.Advance(TimeSpan.FromMinutes(6)); break;
            case "unknown key": request = Signed(Body(), key with { KeyId = "no-such-key" }); break;
            case "revoked key": await Change(psp => psp.Keys.Single().Status = PspKeyStatus.Revoked); break;
            case "suspended psp": await Change(psp => psp.Status = PspStatus.Suspended); break;
        }

        var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("invalid_signature", await Code(response));
        await using var db = database.CreateContext();
        Assert.False(await db.PaymentRequests.AnyAsync(p => db.Merchants.Any(m => m.Id == p.MerchantRef && m.MerchantId == _merchantId)));
    }

    private string Body(
        string stan = "000001", decimal amount = 110.00m, string currency = "RSD", string paymentMethod = "CARD",
        int minutesToDeadline = 10, string? merchantId = null) =>
        JsonSerializer.Serialize(new
        {
            merchantId = merchantId ?? _merchantId,
            stan,
            pspTimestamp = Now,
            amount,
            currency,
            paymentMethod,
            expiresAt = Now.AddMinutes(minutesToDeadline),
        });

    private Task<HttpResponseMessage> Send(string json) => _client.SendAsync(Signed(json, _key));

    /// <summary>Signs the request with the PSP's key, exactly as the PSP does.</summary>
    private HttpRequestMessage Signed(string json, IssuedPspKey key)
    {
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var request = new HttpRequestMessage(HttpMethod.Post, RequestPath) { Content = JsonBody(json) };
        request.Headers.Add(RequestSignature.KeyIdHeader, key.KeyId);
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(key.Secret), RequestSignature.CanonicalString("POST", RequestPath, timestamp, Encoding.UTF8.GetBytes(json))));
        return request;
    }

    private static StringContent JsonBody(string json) => new(json, Encoding.UTF8, "application/json");

    private async Task<(string PspId, IssuedPspKey Key, string MerchantId)> RegisterPspWithMerchant()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var (pspId, merchantId) = (NewId(), NewId());
        var psp = await scope.ServiceProvider.GetRequiredService<RegisterPspHandler>().Handle(
            new RegisterPspCommand(pspId, "Test PSP", "https://psp.test/callback", "https://psp.test/return"), CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(merchantId, "Test merchant", pspId, "RSD"), CancellationToken.None);
        return (pspId, psp.Value.Key, merchantId);
    }

    private async Task Change(Action<PspClient> change)
    {
        await using var db = database.CreateContext();
        change(await db.PspClients.Include(p => p.Keys).SingleAsync(p => p.PspId == _pspId));
        await db.SaveChangesAsync();
    }

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();

    private static async Task<string?> PaymentId(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("paymentId").GetString();

    private static async Task<string?> Code(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
