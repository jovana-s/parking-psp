using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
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
using Psp.BankIntegration;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Bank;

/// <summary>The bank tells the PSP how a payment ended. Runs the whole application with real, signed requests.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class BankCallbackTests(DatabaseFixture database) : IAsyncLifetime
{
    private const string CallbackPath = "/bank/callbacks";
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, 123, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly string _bankMerchantId = $"BANK-{Guid.NewGuid():N}";
    private readonly Guid _globalId = Guid.NewGuid();
    private readonly string _paymentId = Guid.NewGuid().ToString("N");
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private Guid _transactionId;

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
            host.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(_clock);
                services.RemoveStatusWorker();
                // Only the callbacks tell the outcome here: asked for the status, the bank does not answer.
                services.AddHttpClient<BankClient>().ConfigurePrimaryHttpMessageHandler(() => new FakeBankStatus());
            });
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        _transactionId = await CreateWaitingTransaction();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task An_approved_payment_becomes_successful_and_a_repeated_callback_changes_nothing()
    {
        var first = await Send(Body());
        var repeated = await Send(Body());

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, repeated.StatusCode));
        var transaction = await LoadTransaction();
        Assert.Equal((TransactionStatus.Success, _globalId.ToString()), (transaction.Status, transaction.GlobalTransactionId));
        Assert.Equal(Now.AddMinutes(-1).UtcDateTime, transaction.AcquirerTimestamp); // the bank's time, not the PSP's
        Assert.Single(transaction.Events, e => e is { ToStatus: TransactionStatus.Success, Source: TransactionEventSource.PaymentCallback });

        // One message for the merchant, with the transaction object from the contract.
        await using var db = database.CreateContext();
        var webhook = await db.WebhookMessages.SingleAsync(m => m.TransactionId == _transactionId);
        Assert.Equal(
            $$$"""{"eventId":"{{{webhook.Id}}}","eventType":"transaction.status_changed","occurredAt":"2026-12-24T10:00:00.123Z","transaction":{"transactionId":"{{{_transactionId}}}","merchantOrderId":"{{{transaction.MerchantOrderId}}}","status":"SUCCESS","amount":110.00,"currency":"RSD","paymentMethod":"CARD","globalTransactionId":"{{{_globalId}}}","acquirerTimestamp":"2026-12-24T09:59:00.123Z","expiresAt":"2026-12-24T10:10:00.123Z","refund":null}}""",
            webhook.Payload);
    }

    [Fact]
    public async Task A_declined_payment_becomes_failed_with_the_reason()
    {
        await Send(Body(status: "DECLINED", declineReason: "insufficient_funds"));

        var transaction = await LoadTransaction();
        Assert.Equal(TransactionStatus.Failed, transaction.Status);
        Assert.Contains("insufficient_funds", transaction.Events.Single(e => e.ToStatus == TransactionStatus.Failed).Details);
    }

    [Fact]
    public async Task Simultaneous_callbacks_change_the_status_once()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Send(Body())));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single((await LoadTransaction()).Events, e => e.ToStatus == TransactionStatus.Success);
    }

    [Theory]
    [InlineData("changed body")]
    [InlineData("other secret")]
    [InlineData("no signature")]
    [InlineData("6 minutes old")]
    public async Task A_callback_not_signed_by_the_bank_changes_nothing(string situation)
    {
        var request = Signed(Body(), situation == "other secret" ? TestKeys.BankSecret : TestKeys.BankCallbackSecret);
        switch (situation)
        {
            // An attacker turns a declined payment into an approved one.
            case "changed body": request = Signed(Body(status: "DECLINED")); request.Content = Json(Body()); break;
            case "no signature": request.Headers.Remove(RequestSignature.SignatureHeader); break;
            case "6 minutes old": _clock.Advance(TimeSpan.FromMinutes(6)); break;
        }

        var response = await _client.SendAsync(request);

        await AssertRefused(response, HttpStatusCode.Unauthorized, "invalid_signature");
    }

    [Theory]
    [InlineData(1.00, "RSD")]
    [InlineData(110.00, "EUR")]
    public async Task Another_amount_or_currency_is_refused(double amount, string currency)
    {
        await AssertRefused(await Send(Body(amount: (decimal)amount, currency: currency)), HttpStatusCode.UnprocessableEntity, "amount_mismatch");
    }

    [Fact]
    public async Task A_transaction_moved_to_another_order_in_the_database_is_not_confirmed()
    {
        await using (var db = database.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE transactions SET merchant_order_id = REVERSE(merchant_order_id) WHERE id = {_transactionId}");
        }

        await AssertRefused(await Send(Body()), HttpStatusCode.UnprocessableEntity, "amount_mismatch");
    }

    [Fact]
    public async Task Unknown_payments_and_incomplete_callbacks_are_refused()
    {
        await AssertRefused(await Send(Body(stan: "999999")), HttpStatusCode.NotFound, "unknown_payment");
        await AssertRefused(await Send("""{"status":"APPROVED"}"""), HttpStatusCode.BadRequest, "invalid_request");
        await AssertRefused(await Send("not json"), HttpStatusCode.BadRequest, "invalid_request");
    }

    [Fact]
    public async Task A_different_outcome_cannot_replace_the_first_one()
    {
        await Send(Body(status: "DECLINED"));

        var response = await Send(Body());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(TransactionStatus.Failed, (await LoadTransaction()).Status);
    }

    [Fact]
    public async Task A_returning_customer_waits_for_the_outcome_and_then_goes_to_the_merchant()
    {
        var page = (await _client.GetAsync($"/payments/return?paymentId={_paymentId}")).Headers.Location!.OriginalString;

        // The return itself says nothing about the outcome, so nothing changes until the bank confirms it.
        var waiting = await _client.GetAsync(page);
        Assert.Equal((HttpStatusCode.OK, "3"), (waiting.StatusCode, waiting.Headers.GetValues("Refresh").Single()));
        Assert.Equal(TransactionStatus.AwaitingPayment, (await LoadTransaction()).Status);

        await Send(Body());
        var finished = await _client.GetAsync(page);

        var orderId = (await LoadTransaction()).MerchantOrderId;
        Assert.Equal($"https://merchant.test/success?merchantOrderId={orderId}", finished.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/payments/return?paymentId=unknown")).StatusCode);
    }

    private async Task AssertRefused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        await using var db = database.CreateContext();
        Assert.False(await db.WebhookMessages.AnyAsync(m => m.TransactionId == _transactionId));
        Assert.Equal(TransactionStatus.AwaitingPayment, (await LoadTransaction()).Status);
    }

    private string Body(
        string status = "APPROVED", decimal amount = 110.00m, string currency = "RSD", string stan = "004512", string? declineReason = null) =>
        JsonSerializer.Serialize(new
        {
            eventId = Guid.Parse("5f0c6a8e-3b1d-4c2e-9a7f-1d2e3f4a5b6c"),
            merchantId = _bankMerchantId,
            stan,
            pspTimestamp = Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
            paymentId = _paymentId,
            status,
            globalTransactionId = _globalId,
            acquirerTimestamp = Now.AddMinutes(-1).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
            amount,
            currency,
            declineReason,
        });

    private Task<HttpResponseMessage> Send(string body) => _client.SendAsync(Signed(body));

    private HttpRequestMessage Signed(string body, string secret = TestKeys.BankCallbackSecret)
    {
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        var request = new HttpRequestMessage(HttpMethod.Post, CallbackPath) { Content = Json(body) };
        request.Headers.Add(RequestSignature.KeyIdHeader, "PSP-001");
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(secret), RequestSignature.CanonicalString("POST", CallbackPath, timestamp, Encoding.UTF8.GetBytes(body))));
        return request;
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private async Task<Transaction> LoadTransaction()
    {
        await using var db = database.CreateContext();
        return await db.Transactions.Include(t => t.Events).SingleAsync(t => t.Id == _transactionId);
    }

    /// <summary>A transaction whose customer has chosen the card and is on the bank's page.</summary>
    private async Task<Guid> CreateWaitingTransaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var merchantId = $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
        await services.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(merchantId, "Online parking", "https://merchant.test/success", "https://merchant.test/failed",
                "https://merchant.test/error", "https://merchant.test/webhook",
                [new PaymentMethodSubscription("CARD", $$"""{"bankMerchantId":"{{_bankMerchantId}}"}""")]),
            CancellationToken.None);

        var db = services.GetRequiredService<PspDbContext>();
        var clientId = await db.Clients.Where(c => c.MerchantId == merchantId).Select(c => c.Id).SingleAsync();
        var cardId = await db.PaymentMethods.Where(m => m.Code == "CARD").Select(m => m.Id).SingleAsync();
        var transaction = Transaction.Create(clientId, Guid.NewGuid().ToString("N"), 110.00m, "RSD", Now.UtcDateTime,
            Now.AddMinutes(10).UtcDateTime, RandomNumberGenerator.GetHexString(22), Now.UtcDateTime);
        transaction.SetAmountHmac(services.GetRequiredService<AmountSigner>().Sign(transaction));
        transaction.ChoosePaymentMethod(cardId, Now.UtcDateTime);
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();

        var bankDb = services.GetRequiredService<BankDbContext>();
        bankDb.BankRequests.Add(new BankRequest
        {
            TransactionId = transaction.Id, BankMerchantId = _bankMerchantId, Stan = "004512", PspTimestamp = Now.UtcDateTime,
            PaymentId = _paymentId,
        });
        await bankDb.SaveChangesAsync();
        return transaction.Id;
    }
}
