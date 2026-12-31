using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.Callbacks;
using Bank.Api.Features.Cards;
using Bank.Api.Features.Payments;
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
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Refunds;

/// <summary>Runs the whole application: a registered PSP asks for refunds with signed requests, as in the contract.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RefundPaymentTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, 123, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now.AddTicks(4567)); // more precise than the contract and the database
    private readonly CardSecurity _cardSecurity = TestKeys.CardSecurity();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private IssuedPspKey _key = null!;
    private string _merchantId = null!;
    private string _accountNumber = null!;
    private CardDetails _card = null!;
    private int _stan;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            TestKeys.Configure(host);
            host.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(_clock));
        });
        _client = _factory.CreateClient();
        (_key, _merchantId) = await RegisterPspWithMerchant();
        (_accountNumber, _card) = await IssueCard(balance: 250m);
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_refund_returns_exactly_the_paid_amount_to_the_account()
    {
        var refunded = await Pay();
        await Pay(); // the other payment from the account stays reserved
        Assert.Equal(220m, await Reserved());

        var response = await Refund(refunded, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("COMPLETED", "2026-12-26T10:00:00.123Z"), (Text(body, "status"), Text(body, "completedAt")));
        Assert.Equal(110m, await Reserved());
        await using var db = database.CreateContext();
        var transaction = await db.BankTransactions.SingleAsync(t => t.GlobalTransactionId == refunded);
        Assert.Equal(BankTransactionStatus.Refunded, transaction.Status);
        Assert.Equal(HoldStatus.Released, (await db.Holds.SingleAsync(h => h.BankTransactionId == transaction.Id)).Status);
        Assert.Equal(body.GetProperty("refundId").GetGuid(), (await db.Refunds.SingleAsync(r => r.BankTransactionId == transaction.Id)).Id);
    }

    [Fact]
    public async Task A_repeated_request_gets_the_same_answer_and_another_refund_of_the_payment_is_refused()
    {
        var paid = await Pay();
        await Pay();
        var key = Guid.NewGuid();

        var first = await Refund(paid, key);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var repeated = await Refund(paid, key);
        var another = await Refund(paid, Guid.NewGuid());

        Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await repeated.Content.ReadAsStringAsync());
        await AssertRefused(another, HttpStatusCode.Conflict, "already_refunded");
        Assert.Equal(110m, await Reserved());
    }

    [Fact]
    public async Task Simultaneous_refunds_return_the_money_once()
    {
        var paid = await Pay();
        await Pay();
        var key = Guid.NewGuid();

        // Half of them repeat one request, the others are different refunds of the same payment.
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Refund(paid, i % 2 == 0 ? key : Guid.NewGuid())));

        Assert.All(responses, r => Assert.True(r.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict));
        Assert.Contains(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(110m, await Reserved());
    }

    [Fact]
    public async Task The_returned_money_can_be_spent_again()
    {
        var paid = await Pay();
        await Pay();
        Assert.Equal(BankTransactionStatus.Declined, await StatusOf(await Pay())); // 30 of 250 is left

        await Refund(paid, Guid.NewGuid());

        Assert.Equal(BankTransactionStatus.Approved, await StatusOf(await Pay()));
    }

    [Fact]
    public async Task A_wrong_refund_is_refused_changes_nothing_and_does_not_block_the_correct_one()
    {
        var paid = await Pay();
        var declined = await Pay(_card with { Cvv = _card.Cvv == "123" ? "124" : "123" });
        var key = Guid.NewGuid();

        await AssertRefused(await Refund(paid, key, amount: 109.99m), HttpStatusCode.UnprocessableEntity, "amount_mismatch");
        await AssertRefused(await Refund(paid, key, currency: "EUR"), HttpStatusCode.UnprocessableEntity, "amount_mismatch");
        await AssertRefused(await Refund(declined, key), HttpStatusCode.UnprocessableEntity, "not_refundable");
        await AssertRefused(await Refund(paid, idempotencyKey: null), HttpStatusCode.BadRequest, "invalid_request");
        Assert.Equal(110m, await Reserved());
        await using var db = database.CreateContext();
        Assert.Equal(2, await db.AuditLog.CountAsync(e => e.Action == AuditAction.RefundRefused && !e.Succeeded && e.Target == $"payment:{paid}"));

        Assert.Equal(HttpStatusCode.OK, (await Refund(paid, key)).StatusCode);
        await AssertRefused(await Refund(await Pay(), key), HttpStatusCode.Conflict, "idempotency_key_reused");
        Assert.Equal(110m, await Reserved());
    }

    [Fact]
    public async Task Only_the_psp_of_the_merchant_can_refund()
    {
        var paid = await Pay();
        var (otherPsp, _) = await RegisterPspWithMerchant();
        var forged = _key with { Secret = otherPsp.Secret };

        await AssertRefused(await Refund(paid, Guid.NewGuid(), signedWith: otherPsp), HttpStatusCode.NotFound, "unknown_transaction");
        await AssertRefused(await Refund(Guid.NewGuid(), Guid.NewGuid()), HttpStatusCode.NotFound, "unknown_transaction");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Refund(paid, Guid.NewGuid(), signedWith: forged)).StatusCode);
        Assert.Equal(110m, await Reserved());
    }

    private async Task<HttpResponseMessage> Refund(
        Guid globalTransactionId, Guid? idempotencyKey, decimal amount = 110m, string currency = "RSD", IssuedPspKey? signedWith = null)
    {
        const string path = "/api/v1/refunds";
        var key = signedWith ?? _key;
        var body = JsonSerializer.SerializeToUtf8Bytes(new { globalTransactionId, amount, currency, reason = "SERVICE_NOT_PROVIDED" });
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add(RequestSignature.KeyIdHeader, key.KeyId);
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(key.Secret), RequestSignature.CanonicalString("POST", path, timestamp, body)));
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey.ToString());
        }

        return await _client.SendAsync(request);
    }

    /// <summary>Opens a payment of 110 RSD and makes its only attempt.</summary>
    /// <returns>The global transaction ID of the outcome.</returns>
    private async Task<Guid> Pay(CardDetails? card = null)
    {
        await using var db = database.CreateContext();
        var now = _clock.GetUtcNow().UtcDateTime;
        var merchantRef = await db.Merchants.Where(m => m.MerchantId == _merchantId).Select(m => m.Id).SingleAsync();
        var payment = PaymentRequest.Create(Guid.NewGuid().ToString("N")[..22], merchantRef, (++_stan).ToString("D6"), now,
            110m, "RSD", PayMethod.Card, now.AddMinutes(10), now);
        db.PaymentRequests.Add(payment);
        await db.SaveChangesAsync();
        await new PayByCardHandler(db, _cardSecurity, new PaymentCompletion(db), new CallbackQueue(), _clock, NullLogger<PayByCardHandler>.Instance)
            .Handle(payment.PaymentId, card ?? _card, CancellationToken.None);
        return await db.BankTransactions.Where(t => t.PaymentRequestId == payment.Id).Select(t => t.GlobalTransactionId).SingleAsync();
    }

    private async Task<BankTransactionStatus> StatusOf(Guid globalTransactionId)
    {
        await using var db = database.CreateContext();
        return (await db.BankTransactions.SingleAsync(t => t.GlobalTransactionId == globalTransactionId)).Status;
    }

    private async Task<decimal> Reserved()
    {
        await using var db = database.CreateContext();
        return (await db.Accounts.SingleAsync(a => a.AccountNumber == _accountNumber)).Reserved;
    }

    private async Task<(IssuedPspKey Key, string MerchantId)> RegisterPspWithMerchant()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var (pspId, merchantId) = (NewId(), NewId());
        var psp = await scope.ServiceProvider.GetRequiredService<RegisterPspHandler>().Handle(
            new RegisterPspCommand(pspId, "Test PSP", "https://psp.test/callback", "https://psp.test/return"), CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(merchantId, "Test merchant", pspId, "RSD"), CancellationToken.None);
        return (psp.Value.Key, merchantId);
    }

    private async Task<(string AccountNumber, CardDetails Card)> IssueCard(decimal balance)
    {
        await using var db = database.CreateContext();
        var account = (await new OpenAccountHandler(db, _clock).Handle(new OpenAccountCommand("RSD", balance), CancellationToken.None)).Value;
        var card = (await new IssueCardHandler(db, TestKeys.Protector(), _cardSecurity, _clock).Handle(
            new IssueCardCommand(account.AccountNumber, "Ana Anic", "VISA", "12/29"), CancellationToken.None)).Value;
        return (account.AccountNumber, new CardDetails(card.Pan, card.HolderName, new CardExpiry(12, 2029), card.Cvv));
    }

    private static async Task AssertRefused(HttpResponseMessage response, HttpStatusCode status, string code) =>
        Assert.Equal((status, code), (response.StatusCode, Text(await response.Content.ReadFromJsonAsync<JsonElement>(), "code")));

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();

    private static string? Text(JsonElement body, string property) => body.GetProperty(property).GetString();
}
