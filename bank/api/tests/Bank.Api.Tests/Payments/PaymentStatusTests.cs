using System.Globalization;
using System.Net;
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

namespace Bank.Api.Tests.Payments;

/// <summary>Runs the whole application: a registered PSP asks with signed requests, as in the contract.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PaymentStatusTests(DatabaseFixture database) : IAsyncLifetime
{
    private const string Stan = "004512";
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, 123, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly CardSecurity _cardSecurity = TestKeys.CardSecurity();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private IssuedPspKey _key = null!;
    private string _merchantId = null!;
    private string _paymentId = null!;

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
        _paymentId = await OpenPayment();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task An_open_payment_is_created_and_after_the_deadline_it_is_expired_for_good()
    {
        var open = await Status();
        _clock.Advance(TimeSpan.FromMinutes(10));
        var expired = await Status();

        Assert.Equal("CREATED", Text(open, "status"));
        Assert.Equal("EXPIRED", Text(expired, "status"));
        Assert.Equal(JsonValueKind.Null, expired.GetProperty("globalTransactionId").ValueKind);
        await using var db = database.CreateContext();
        Assert.Equal(PaymentRequestStatus.Expired, (await db.PaymentRequests.SingleAsync(p => p.PaymentId == _paymentId)).Status);
    }

    [Fact]
    public async Task A_paid_payment_is_approved_with_everything_the_callback_would_say_even_after_the_deadline()
    {
        await Pay(await IssueCard(balance: 1_000m));
        _clock.Advance(TimeSpan.FromHours(1));

        var status = await Status();

        await using var db = database.CreateContext();
        var outcome = await db.BankTransactions.SingleAsync(t => db.PaymentRequests.Any(p => p.Id == t.PaymentRequestId && p.PaymentId == _paymentId));
        Assert.Equal(("APPROVED", _paymentId, "RSD"), (Text(status, "status"), Text(status, "paymentId"), Text(status, "currency")));
        Assert.Equal(110.00m, status.GetProperty("amount").GetDecimal());
        Assert.Equal(outcome.GlobalTransactionId, status.GetProperty("globalTransactionId").GetGuid());
        Assert.Equal("2026-12-26T10:00:00.123Z", Text(status, "acquirerTimestamp"));
    }

    [Fact]
    public async Task A_declined_payment_says_why()
    {
        await Pay(await IssueCard(balance: 1m));

        var status = await Status();

        Assert.Equal(("DECLINED", "insufficient_funds"), (Text(status, "status"), Text(status, "declineReason")));
    }

    [Fact]
    public async Task A_payment_checked_at_its_deadline_while_the_customer_pays_never_ends_both_ways()
    {
        var card = await IssueCard(balance: 1_000m);
        // The page read its clock just before the deadline, the check just after it.
        var pageClock = new FakeTimeProvider(Now.AddMinutes(10).AddMilliseconds(-1));
        _clock.Advance(TimeSpan.FromMinutes(10));

        var check = Status();
        await Task.WhenAll(check, Pay(card, pageClock));

        // Whichever came first, the answer the PSP got is the final truth.
        await using var db = database.CreateContext();
        var isCharged = await db.BankTransactions.AnyAsync(t => db.PaymentRequests.Any(p => p.Id == t.PaymentRequestId && p.PaymentId == _paymentId));
        Assert.Equal(isCharged ? "APPROVED" : "EXPIRED", Text(await check, "status"));
    }

    [Fact]
    public async Task An_unknown_payment_and_a_payment_of_another_psp_get_the_same_answer()
    {
        var (otherKey, _) = await RegisterPspWithMerchant();

        var unknown = await Ask(_key, stan: "000009");
        var foreign = await Ask(otherKey);

        Assert.Equal((HttpStatusCode.NotFound, "unknown_payment"), (unknown.StatusCode, await Code(unknown)));
        Assert.Equal((HttpStatusCode.NotFound, "unknown_payment"), (foreign.StatusCode, await Code(foreign)));
    }

    [Fact]
    public async Task A_request_without_the_key_or_with_a_changed_query_is_rejected()
    {
        var incomplete = await _client.SendAsync(Signed("/api/v1/payments/status?stan=004512", _key));
        var changed = Signed(Path(), _key);
        changed.RequestUri = new Uri(Path("000009"), UriKind.Relative);

        Assert.Equal((HttpStatusCode.BadRequest, "invalid_request"), (incomplete.StatusCode, await Code(incomplete)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.SendAsync(changed)).StatusCode);
    }

    private async Task<JsonElement> Status()
    {
        var response = await Ask(_key);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private Task<HttpResponseMessage> Ask(IssuedPspKey key, string stan = Stan) => _client.SendAsync(Signed(Path(stan), key));

    private string Path(string stan = Stan) =>
        $"/api/v1/payments/status?merchantId={_merchantId}&stan={stan}&pspTimestamp={Uri.EscapeDataString(Now.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture))}";

    /// <summary>Signs the request with the PSP's key, exactly as the PSP does. A GET has no body.</summary>
    private HttpRequestMessage Signed(string pathAndQuery, IssuedPspKey key)
    {
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var request = new HttpRequestMessage(HttpMethod.Get, pathAndQuery);
        request.Headers.Add(RequestSignature.KeyIdHeader, key.KeyId);
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(key.Secret), RequestSignature.CanonicalString("GET", pathAndQuery, timestamp, [])));
        return request;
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

    private async Task<string> OpenPayment()
    {
        await using var db = database.CreateContext();
        var merchantRef = await db.Merchants.Where(m => m.MerchantId == _merchantId).Select(m => m.Id).SingleAsync();
        var payment = PaymentRequest.Create(Guid.NewGuid().ToString("N")[..22], merchantRef, Stan, Now.UtcDateTime,
            110m, "RSD", PayMethod.Card, Now.AddMinutes(10).UtcDateTime, Now.UtcDateTime);
        db.PaymentRequests.Add(payment);
        await db.SaveChangesAsync();
        return payment.PaymentId;
    }

    /// <summary>Without the callback worker, so nothing is sent anywhere: the callback is "lost".</summary>
    private async Task Pay(CardDetails card, TimeProvider? clock = null)
    {
        await using var db = database.CreateContext();
        await new PayByCardHandler(db, _cardSecurity, new PaymentCompletion(db), new CallbackQueue(), clock ?? _clock, NullLogger<PayByCardHandler>.Instance)
            .Handle(_paymentId, card, CancellationToken.None);
    }

    private async Task<CardDetails> IssueCard(decimal balance)
    {
        await using var db = database.CreateContext();
        var account = (await new OpenAccountHandler(db, _clock).Handle(new OpenAccountCommand("RSD", balance), CancellationToken.None)).Value;
        var card = (await new IssueCardHandler(db, TestKeys.Protector(), _cardSecurity, _clock).Handle(
            new IssueCardCommand(account.AccountNumber, "Ana Anic", "VISA", "12/29"), CancellationToken.None)).Value;
        return new CardDetails(card.Pan, card.HolderName, new CardExpiry(12, 2029), card.Cvv);
    }

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();

    private static string? Text(JsonElement body, string property) => body.GetProperty(property).GetString();

    private static async Task<string?> Code(HttpResponseMessage response) =>
        Text(await response.Content.ReadFromJsonAsync<JsonElement>(), "code");
}
