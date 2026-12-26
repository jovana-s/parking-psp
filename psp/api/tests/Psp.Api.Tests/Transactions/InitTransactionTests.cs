using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Features.Merchants;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Transactions;

/// <summary>Runs the whole application: a merchant signs real requests, as Parking will.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class InitTransactionTests(DatabaseFixture database) : IAsyncLifetime
{
    private const string RequestPath = "/api/v1/transactions";
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private IssuedApiKey _key = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            host.UseSetting("Bank:KeyId", "psp-001-test");
            host.UseSetting("Bank:Secret", TestKeys.BankSecret);
            host.UseSetting("Bank:CallbackSecret", TestKeys.BankCallbackSecret);
            host.UseSetting("SecretEncryption:CurrentKeyId", TestKeys.CurrentKeyId);
            host.UseSetting($"SecretEncryption:Keys:{TestKeys.CurrentKeyId}", TestKeys.MasterKey);
            host.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(_clock).RemoveStatusWorker());
        });
        _client = _factory.CreateClient();

        await using var scope = _factory.Services.CreateAsyncScope();
        var registered = await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(
                $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant(), "Test merchant", "https://merchant.test/success",
                "https://merchant.test/failed", "https://merchant.test/error", "https://merchant.test/webhook",
                [new PaymentMethodSubscription("CARD", "{}")]),
            CancellationToken.None);
        _key = registered.Value.ApiKey;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Opening_a_transaction_returns_an_unguessable_payment_address_and_records_the_first_status()
    {
        var orderId = NewOrderId();

        var response = await Send(orderId, Order(orderId));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var transactionId = body.GetProperty("transactionId").GetGuid();
        var paymentUrl = body.GetProperty("paymentUrl").GetString()!;
        Assert.Equal("INITIATED", body.GetProperty("status").GetString());

        await using var db = database.CreateContext();
        var transaction = await db.Transactions.Include(t => t.Events).SingleAsync(t => t.Id == transactionId);
        Assert.Equal(110.00m, transaction.Amount);
        Assert.Equal($"http://localhost:5102/pay/{transaction.PaymentToken}", paymentUrl);
        Assert.DoesNotContain(transactionId.ToString(), paymentUrl);
        Assert.Equal(TransactionStatus.Initiated, Assert.Single(transaction.Events).ToStatus);
    }

    [Fact]
    public async Task A_repeated_order_returns_the_same_transaction_and_a_changed_one_is_a_conflict()
    {
        var orderId = NewOrderId();
        var first = await Send(orderId, Order(orderId));

        var again = await Send(orderId, Order(orderId));
        var changed = await Send(orderId, Order(orderId, amount: 1.00m));

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(await TransactionId(first), await TransactionId(again));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal("order_conflict", await Code(changed));
    }

    [Fact]
    public async Task A_double_click_opens_only_one_transaction()
    {
        var orderId = NewOrderId();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Send(orderId, Order(orderId))));

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Created);
        Assert.All(responses, r => Assert.True(r.IsSuccessStatusCode));
        Assert.Single((await Task.WhenAll(responses.Select(TransactionId))).Distinct());
    }

    [Theory]
    [InlineData("other-key", 110.00, "RSD", 10, HttpStatusCode.BadRequest, "idempotency_key_mismatch")]
    [InlineData(null, 110.001, "RSD", 10, HttpStatusCode.BadRequest, "invalid_request")]
    [InlineData(null, 110.00, "USD", 10, (HttpStatusCode)422, "currency_not_supported")]
    [InlineData(null, 110.00, "RSD", -1, (HttpStatusCode)422, "deadline_passed")]
    [InlineData(null, 110.00, "RSD", 61, (HttpStatusCode)422, "deadline_passed")]
    public async Task Invalid_orders_are_rejected(
        string? idempotencyKey, double amount, string currency, int minutesToDeadline, HttpStatusCode expectedStatus, string expectedCode)
    {
        var orderId = NewOrderId();

        var response = await Send(idempotencyKey ?? orderId, Order(orderId, (decimal)amount, currency, minutesToDeadline));

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal(expectedCode, await Code(response));
    }

    private static string NewOrderId() => Guid.NewGuid().ToString("N");

    private static string Order(string orderId, decimal amount = 110.00m, string currency = "RSD", int minutesToDeadline = 10) =>
        JsonSerializer.Serialize(new
        {
            merchantOrderId = orderId,
            amount,
            currency,
            merchantTimestamp = Now.AddSeconds(-2),
            expiresAt = Now.AddMinutes(minutesToDeadline),
        });

    /// <summary>Signs the request with the merchant's key, exactly as the merchant does.</summary>
    private Task<HttpResponseMessage> Send(string idempotencyKey, string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        var request = new HttpRequestMessage(HttpMethod.Post, RequestPath) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("Idempotency-Key", idempotencyKey);
        request.Headers.Add(RequestSignature.KeyIdHeader, _key.KeyId);
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(_key.Secret), RequestSignature.CanonicalString("POST", RequestPath, timestamp, body)));
        return _client.SendAsync(request);
    }

    private static async Task<Guid> TransactionId(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("transactionId").GetGuid();

    private static async Task<string?> Code(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
}
