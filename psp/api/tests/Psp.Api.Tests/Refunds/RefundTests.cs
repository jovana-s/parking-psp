using System.Net;
using System.Net.Http.Headers;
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
using Psp.Api.Features.Refunds;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.BankIntegration;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Refunds;

/// <summary>A merchant asks for a refund with a signed request, and the PSP gets the money back from the bank. The bank is a double, the rest is real.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RefundTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FakeBank _bank = new();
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
            host.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(_clock).RemoveWorkers();
                services.AddHttpClient<BankClient>().ConfigurePrimaryHttpMessageHandler(() => _bank);
            });
        });
        _client = _factory.CreateClient();
        _merchant = await RegisterMerchant();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_refund_is_accepted_at_once_and_carried_out_in_the_background()
    {
        var paid = await AddTransaction();

        var response = await Request(paid, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var accepted = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PENDING", accepted.GetProperty("status").GetString());
        Assert.Equal(TransactionStatus.RefundPending, (await Load(paid.Id)).Status);
        Assert.Empty(_bank.Requests);

        await SendDue();

        Assert.Equal(TransactionStatus.Refunded, (await Load(paid.Id)).Status);
        // The bank gets the PSP's own ID of the refund as the key, and everything is signed.
        var refundId = accepted.GetProperty("refundId").GetGuid();
        var sent = Assert.Single(_bank.Requests);
        Assert.Equal((refundId.ToString(), "POST /api/v1/refunds"), (sent.Key, sent.Address));
        Assert.Equal($$"""{"globalTransactionId":"{{_globalId}}","amount":110.00,"currency":"RSD","reason":"SERVICE_NOT_PROVIDED"}""", sent.Body);
        Assert.True(sent.IsSigned);
        var webhook = Assert.Single(await Webhooks(paid.Id));
        Assert.Equal("transaction.status_changed", webhook.GetProperty("eventType").GetString());
        var described = webhook.GetProperty("transaction");
        Assert.Equal(("REFUNDED", "COMPLETED"), (described.GetProperty("status").GetString(), described.GetProperty("refund").GetProperty("status").GetString()));
    }

    [Fact]
    public async Task While_the_bank_does_not_answer_the_same_refund_is_sent_again()
    {
        var paid = await AddTransaction();
        await Request(paid, Guid.NewGuid());
        _bank.Answers.Enqueue(null);
        _bank.Answers.Enqueue((HttpStatusCode.InternalServerError, ""));
        _bank.Answers.Enqueue((HttpStatusCode.Unauthorized, """{"code":"invalid_signature"}"""));

        await SendDue();
        await SendDue(); // not due yet
        Assert.Single(_bank.Requests);
        Assert.Equal(TransactionStatus.RefundPending, (await Load(paid.Id)).Status);
        for (var i = 0; i < 3; i++)
        {
            _clock.Advance(TimeSpan.FromHours(1));
            await SendDue();
        }

        Assert.Equal(TransactionStatus.Refunded, (await Load(paid.Id)).Status);
        Assert.Equal(4, _bank.Requests.Count);
        Assert.Single(_bank.Requests.Select(r => (r.Key, r.Body)).Distinct());
        Assert.Single(await Webhooks(paid.Id));
    }

    [Fact]
    public async Task A_refund_refused_by_the_bank_leaves_the_transaction_paid_and_a_new_one_is_possible()
    {
        var paid = await AddTransaction();
        var key = Guid.NewGuid();
        await Request(paid, key);
        _bank.Answers.Enqueue((HttpStatusCode.UnprocessableEntity, """{"code":"not_refundable"}"""));

        await SendDue();

        Assert.Equal(TransactionStatus.Success, (await Load(paid.Id)).Status);
        var webhook = Assert.Single(await Webhooks(paid.Id));
        Assert.Equal("refund.failed", webhook.GetProperty("eventType").GetString());
        Assert.Equal("The bank refused the refund: not_refundable.",
            webhook.GetProperty("transaction").GetProperty("refund").GetProperty("failureReason").GetString());

        // The same request only gets the known outcome; another refund is a new attempt.
        var repeated = await (await Request(paid, key)).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("FAILED", repeated.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Accepted, (await Request(paid, Guid.NewGuid())).StatusCode);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await SendDue();
        Assert.Equal(TransactionStatus.Refunded, (await Load(paid.Id)).Status);
    }

    [Fact]
    public async Task Simultaneous_requests_start_one_refund()
    {
        var paid = await AddTransaction();
        var key = Guid.NewGuid();

        // Half of them repeat one request, the others are different refunds of the same transaction.
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Request(paid, i % 2 == 0 ? key : Guid.NewGuid())));

        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.Accepted);
        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.Conflict));
        await using var db = database.CreateContext();
        Assert.Equal(1, await db.Refunds.CountAsync(r => r.TransactionId == paid.Id));
    }

    [Fact]
    public async Task Only_a_paid_transaction_of_the_merchant_is_refunded_for_its_exact_amount()
    {
        var paid = await AddTransaction();
        var unpaid = await AddTransaction(isPaid: false);
        var other = await RegisterMerchant();
        var key = Guid.NewGuid();

        await AssertRefused(await Request(paid, key, amount: 1m), HttpStatusCode.UnprocessableEntity, "amount_mismatch");
        await AssertRefused(await Request(unpaid, key), HttpStatusCode.UnprocessableEntity, "not_refundable");
        await AssertRefused(await Request(paid, key, signedBy: other), HttpStatusCode.NotFound, "unknown_transaction");
        await AssertRefused(await Request(paid, key: null), HttpStatusCode.BadRequest, "invalid_request");
        Assert.Equal(TransactionStatus.Success, (await Load(paid.Id)).Status);

        await Request(paid, key);
        await AssertRefused(await Request(paid, Guid.NewGuid()), HttpStatusCode.Conflict, "refund_in_progress");
        await SendDue();
        await AssertRefused(await Request(paid, Guid.NewGuid()), HttpStatusCode.Conflict, "already_refunded");
    }

    [Fact]
    public async Task An_amount_changed_in_the_database_is_not_refunded()
    {
        var paid = await AddTransaction();
        await using (var db = database.CreateContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE transactions SET amount = 9999 WHERE id = {paid.Id}");
        }

        await AssertRefused(await Request(paid, Guid.NewGuid(), amount: 9999m), HttpStatusCode.UnprocessableEntity, "transaction_tampered");
    }

    private static async Task AssertRefused(HttpResponseMessage response, HttpStatusCode status, string code) =>
        Assert.Equal((status, code), (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()));

    /// <summary>What the background job does in one round.</summary>
    private async Task SendDue()
    {
        IReadOnlyList<Guid> taken;
        do
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            taken = await scope.ServiceProvider.GetRequiredService<DueRefunds>().Take(CancellationToken.None);
            foreach (var id in taken)
            {
                await using var own = _factory.Services.CreateAsyncScope();
                await own.ServiceProvider.GetRequiredService<RefundSender>().Send(id, CancellationToken.None);
            }
        }
        while (taken.Count > 0);
    }

    private Task<HttpResponseMessage> Request(Transaction transaction, Guid? key, decimal amount = 110.00m, Merchant? signedBy = null)
    {
        const string path = "/api/v1/refunds";
        var merchant = signedBy ?? _merchant;
        var body = JsonSerializer.SerializeToUtf8Bytes(
            new { merchantOrderId = transaction.MerchantOrderId, amount, currency = "RSD", reason = "SERVICE_NOT_PROVIDED" });
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(RequestSignature.KeyIdHeader, merchant.Key.KeyId);
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(merchant.Key.Secret), RequestSignature.CanonicalString("POST", path, timestamp, body)));
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key.ToString());
        }

        return _client.SendAsync(request);
    }

    private async Task<Transaction> Load(Guid id)
    {
        await using var db = database.CreateContext();
        return await db.Transactions.SingleAsync(t => t.Id == id);
    }

    private async Task<List<JsonElement>> Webhooks(Guid transactionId)
    {
        await using var db = database.CreateContext();
        var payloads = await db.WebhookMessages.Where(m => m.TransactionId == transactionId).Select(m => m.Payload).ToListAsync();
        return payloads.ConvertAll(p => JsonSerializer.Deserialize<JsonElement>(p));
    }

    private async Task<Merchant> RegisterMerchant()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var merchantId = $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
        var registered = await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(merchantId, "Test merchant", "https://merchant.test/success", "https://merchant.test/failed",
                "https://merchant.test/error", "https://merchant.test/webhook",
                [new PaymentMethodSubscription("CARD", """{"bankMerchantId":"BANK-MERCH-001"}""")]),
            CancellationToken.None);
        var id = await scope.ServiceProvider.GetRequiredService<PspDbContext>().Clients
            .Where(c => c.MerchantId == merchantId).Select(c => c.Id).SingleAsync();
        return new Merchant(id, registered.Value.ApiKey);
    }

    private async Task<Transaction> AddTransaction(bool isPaid = true)
    {
        await using var db = database.CreateContext();
        var now = Now.UtcDateTime;
        var transaction = Transaction.Create(
            _merchant.Id, Guid.NewGuid().ToString("N"), 110.00m, "RSD", now, now.AddMinutes(10), RandomNumberGenerator.GetHexString(22), now);
        transaction.SetAmountHmac(_factory.Services.GetRequiredService<AmountSigner>().Sign(transaction));
        transaction.ChoosePaymentMethod(await db.PaymentMethods.Where(m => m.Code == "CARD").Select(m => m.Id).SingleAsync(), now);
        if (isPaid)
        {
            transaction.MarkSucceeded(_globalId, now, TransactionEventSource.PaymentCallback, now);
        }

        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();
        return transaction;
    }

    private sealed record Merchant(Guid Id, IssuedApiKey Key);

    private sealed record SentRequest(string Address, string Key, string Body, bool IsSigned);

    /// <summary>Gives the money back, unless another answer is prepared (null: no answer).</summary>
    private sealed class FakeBank : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Body)?> Answers { get; } = new();

        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string Header(string name) => request.Headers.GetValues(name).Single();
            var body = await request.Content!.ReadAsByteArrayAsync(ct);
            var canonical = RequestSignature.CanonicalString("POST", "/api/v1/refunds", Header(RequestSignature.TimestampHeader), body);
            Requests.Add(new SentRequest(
                $"{request.Method} {request.RequestUri!.AbsolutePath}", Header("Idempotency-Key"), Encoding.UTF8.GetString(body),
                RequestSignature.Matches(Convert.FromBase64String(TestKeys.BankSecret), canonical, Header(RequestSignature.SignatureHeader))));

            var answer = Answers.TryDequeue(out var prepared)
                ? prepared ?? throw new HttpRequestException("No answer.")
                : (HttpStatusCode.OK, $$"""{"refundId":"{{Guid.NewGuid()}}","status":"COMPLETED","completedAt":"2026-12-26T10:00:05.000Z"}""");
            return new HttpResponseMessage(answer.Item1) { Content = new StringContent(answer.Item2, Encoding.UTF8, "application/json") };
        }
    }
}
