using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Features.Merchants;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Transactions;

/// <summary>A merchant asks how its transaction stands. Runs the whole application with real, signed requests.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class GetTransactionTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly string _globalId = Guid.NewGuid().ToString();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private Merchant _merchant = null!;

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
            host.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now)).RemoveStatusWorker());
        });
        _client = _factory.CreateClient();
        _merchant = await RegisterMerchant();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_paid_transaction_is_found_by_either_id_with_the_same_content_as_in_the_webhook()
    {
        var transaction = await AddTransaction(isPaid: true);

        var byOrder = await Ask(_merchant, $"merchantOrderId={transaction.MerchantOrderId}");
        var byGlobalId = await Ask(_merchant, $"globalTransactionId={_globalId}");

        Assert.Equal(HttpStatusCode.OK, byOrder.StatusCode);
        var body = await byOrder.Content.ReadAsStringAsync();
        Assert.Equal(
            $$"""{"transactionId":"{{transaction.Id}}","merchantOrderId":"{{transaction.MerchantOrderId}}","status":"SUCCESS","amount":110.00,"currency":"RSD","paymentMethod":"CARD","globalTransactionId":"{{_globalId}}","acquirerTimestamp":"2026-12-26T10:01:00.000Z","expiresAt":"2026-12-26T10:10:00.000Z","refund":null}""",
            body);
        Assert.Equal(body, await byGlobalId.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_transaction_without_an_outcome_has_no_payment_data_yet()
    {
        var transaction = await AddTransaction(isPaid: false);

        var body = await (await Ask(_merchant, $"merchantOrderId={transaction.MerchantOrderId}")).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal("INITIATED", body.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("paymentMethod").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("globalTransactionId").ValueKind);
    }

    [Fact]
    public async Task A_transaction_of_another_merchant_looks_like_one_that_does_not_exist()
    {
        var transaction = await AddTransaction(isPaid: true);
        var other = await RegisterMerchant();

        await AssertRefused(await Ask(other, $"merchantOrderId={transaction.MerchantOrderId}"), HttpStatusCode.NotFound, "unknown_transaction");
        await AssertRefused(await Ask(other, $"globalTransactionId={_globalId}"), HttpStatusCode.NotFound, "unknown_transaction");
        await AssertRefused(await Ask(_merchant, "merchantOrderId=no-such-order"), HttpStatusCode.NotFound, "unknown_transaction");
    }

    [Theory]
    [InlineData("merchantOrderId=")]
    [InlineData("merchantOrderId=a&globalTransactionId=b")]
    public async Task Exactly_one_id_is_required(string query) =>
        await AssertRefused(await Ask(_merchant, query), HttpStatusCode.BadRequest, "invalid_request");

    [Fact]
    public async Task A_paid_transaction_moved_to_another_order_in_the_database_does_not_confirm_that_order()
    {
        var transaction = await AddTransaction(isPaid: true);
        var unpaidOrder = Guid.NewGuid().ToString("N");
        await using (var db = database.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE transactions SET merchant_order_id = {unpaidOrder} WHERE id = {transaction.Id}");
        }

        await AssertRefused(await Ask(_merchant, $"merchantOrderId={unpaidOrder}"), HttpStatusCode.UnprocessableEntity, "transaction_tampered");
    }

    private static async Task AssertRefused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    /// <summary>Signs the request with the merchant's key, exactly as the merchant does. A GET has no body.</summary>
    private Task<HttpResponseMessage> Ask(Merchant merchant, string query)
    {
        var path = $"/api/v1/transactions?{query}";
        var timestamp = Now.ToUnixTimeSeconds().ToString();
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(RequestSignature.KeyIdHeader, merchant.Key.KeyId);
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(merchant.Key.Secret), RequestSignature.CanonicalString("GET", path, timestamp, [])));
        return _client.SendAsync(request);
    }

    private async Task<Merchant> RegisterMerchant()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var merchantId = $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
        var registered = await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(merchantId, "Test merchant", "https://merchant.test/success", "https://merchant.test/failed",
                "https://merchant.test/error", "https://merchant.test/webhook", [new PaymentMethodSubscription("CARD", "{}")]),
            CancellationToken.None);
        var id = await scope.ServiceProvider.GetRequiredService<PspDbContext>().Clients
            .Where(c => c.MerchantId == merchantId).Select(c => c.Id).SingleAsync();
        return new Merchant(id, registered.Value.ApiKey);
    }

    private async Task<Transaction> AddTransaction(bool isPaid)
    {
        await using var db = database.CreateContext();
        var transaction = Transaction.Create(_merchant.Id, Guid.NewGuid().ToString("N"), 110.00m, "RSD", Now.UtcDateTime,
            Now.AddMinutes(10).UtcDateTime, RandomNumberGenerator.GetHexString(22), Now.UtcDateTime);
        transaction.SetAmountHmac(_factory.Services.GetRequiredService<AmountSigner>().Sign(transaction));
        if (isPaid)
        {
            transaction.ChoosePaymentMethod(await db.PaymentMethods.Where(m => m.Code == "CARD").Select(m => m.Id).SingleAsync(), Now.UtcDateTime);
            transaction.MarkSucceeded(_globalId, Now.AddMinutes(1).UtcDateTime, TransactionEventSource.PaymentCallback, Now.UtcDateTime);
        }

        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();
        return transaction;
    }

    private sealed record Merchant(Guid Id, IssuedApiKey Key);
}
