using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Tests.Persistence;
using Psp.BankIntegration;
using Psp.Plugins.Abstractions;
using Psp.Plugins.Card;
using Psp.Plugins.Qr;

namespace Psp.Api.Tests.Bank;

/// <summary>Opening payments in the bank. The bank is replaced by <see cref="FakeBank"/>, the database is real.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class BankPaymentsTests(DatabaseFixture database)
{
    // The first test vector from the PSP–bank contract.
    private const string Secret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";
    private const string Body =
        """{"merchantId":"BANK-MERCH-001","stan":"004512","pspTimestamp":"2026-12-18T13:30:00.123Z","amount":110.00,"currency":"RSD","paymentMethod":"CARD","expiresAt":"2026-12-18T13:40:00.000Z"}""";
    private const string Signature = "0iTVAL4cL5wwLiMzJMW0etWmLNBE5n5vjSkDomULg9o=";
    private const string Opened = """{"paymentId":"q3Jx9vR2bT0kL8mN5pW1zA","paymentUrl":"https://bank.test/pay/q3Jx9vR2bT0kL8mN5pW1zA"}""";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 18, 13, 30, 0, TimeSpan.Zero));
    private readonly FakeBank _bank = new();
    private readonly PaymentContext _payment = new(
        Guid.NewGuid(), 110.00m, "RSD", new DateTime(2026, 12, 18, 13, 40, 0, DateTimeKind.Utc), """{"bankMerchantId":"BANK-MERCH-001"}""");

    [Fact]
    public async Task The_request_has_exactly_the_body_and_signature_from_the_contract()
    {
        _bank.Answers.Enqueue((HttpStatusCode.Created, Opened));
        var request = new BankRequest
        {
            TransactionId = _payment.TransactionId,
            BankMerchantId = "BANK-MERCH-001",
            Stan = "004512",
            PspTimestamp = new DateTime(2026, 12, 18, 13, 30, 0, 123, DateTimeKind.Utc),
        };

        await Client().OpenPayment(request, _payment, "CARD", CancellationToken.None);

        var sent = Assert.Single(_bank.Requests);
        Assert.Equal("POST https://bank.test/api/v1/payments", sent.Address);
        Assert.Equal(Body, sent.Body);
        Assert.Equal(("psp-001-test", "1797600600", Signature), (sent.KeyId, sent.Timestamp, sent.Signature));
    }

    [Fact]
    public async Task The_status_request_has_exactly_the_address_and_signature_from_the_contract()
    {
        _bank.Answers.Enqueue((HttpStatusCode.OK, """{"status":"CREATED"}"""));
        var request = new BankRequest
        {
            TransactionId = _payment.TransactionId,
            BankMerchantId = "BANK-MERCH-001",
            Stan = "004512",
            PspTimestamp = new DateTime(2026, 12, 18, 13, 30, 0, 123, DateTimeKind.Utc),
        };

        await Client().GetStatus(request, CancellationToken.None);

        var sent = Assert.Single(_bank.Requests);
        Assert.Equal("GET https://bank.test/api/v1/payments/status?merchantId=BANK-MERCH-001&stan=004512&pspTimestamp=2026-12-18T13%3A30%3A00.123Z", sent.Address);
        Assert.Equal(("1797600600", "XyRBwlOOw1PKTW4nGe6bQQI6IaeYJEi2vP+oW5ZJ4zE="), (sent.Timestamp, sent.Signature));
    }

    [Fact]
    public async Task After_a_lost_answer_the_same_payment_is_asked_for_again_and_then_remembered()
    {
        _bank.Answers.Enqueue((HttpStatusCode.ServiceUnavailable, ""));
        _bank.Answers.Enqueue((HttpStatusCode.OK, Opened));

        await Assert.ThrowsAsync<HttpRequestException>(Open);
        _clock.Advance(TimeSpan.FromMinutes(1));
        var second = await Open();
        var third = await Open();

        Assert.Equal("https://bank.test/pay/q3Jx9vR2bT0kL8mN5pW1zA", second.RedirectUrl?.AbsoluteUri);
        Assert.Equal(second.RedirectUrl, third.RedirectUrl);

        // The same body means the same STAN and timestamp. The third time the bank was not asked at all.
        Assert.Equal(2, _bank.Requests.Count);
        Assert.Equal(_bank.Requests[0].Body, _bank.Requests[1].Body);
    }

    [Fact]
    public async Task The_card_and_the_qr_code_differ_only_in_what_the_bank_shows()
    {
        foreach (var code in new[] { "CARD", "QR_IPS" })
        {
            // The bank gives every payment its own ID.
            _bank.Answers.Enqueue((HttpStatusCode.Created, Opened.Replace("q3Jx9vR2", Guid.NewGuid().ToString("N")[..8])));
            await using var db = database.CreateBankContext();
            var payments = new BankPayments(new BankRequestStore(db, _clock), Client(), _clock);
            IPaymentMethodPlugin plugin = code == "CARD" ? new CardPaymentPlugin(payments) : new QrPaymentPlugin(payments);

            Assert.Equal(code, plugin.Code);
            Assert.True(plugin.Supports("EUR"));
            await plugin.Start(_payment with { TransactionId = Guid.NewGuid() }, CancellationToken.None);
        }

        Assert.Contains("\"paymentMethod\":\"CARD\"", _bank.Requests[0].Body);
        Assert.Contains("\"paymentMethod\":\"QR\"", _bank.Requests[1].Body);
    }

    [Theory]
    [InlineData(422, "exchange_rate_unavailable", PaymentStartOutcome.Rejected)]
    [InlineData(422, "merchant_inactive", PaymentStartOutcome.Rejected)]
    [InlineData(422, "deadline_passed", PaymentStartOutcome.Expired)]
    public async Task A_refusal_from_the_contract_is_final(int status, string code, PaymentStartOutcome expected)
    {
        _bank.Answers.Enqueue(((HttpStatusCode)status, $$"""{"status":{{status}},"code":"{{code}}"}"""));

        Assert.Equal(expected, (await Open()).Outcome);
    }

    [Theory]
    [InlineData(401, """{"code":"invalid_signature"}""")] // the PSP's key is wrong, which says nothing about the payment
    [InlineData(404, "<html>Not found</html>")]           // not the bank's own answer
    [InlineData(200, """{"paymentId":"x","paymentUrl":"javascript:alert(1)"}""")]
    public async Task Any_other_answer_leaves_the_payment_unknown(int status, string body)
    {
        _bank.Answers.Enqueue(((HttpStatusCode)status, body));

        await Assert.ThrowsAsync<HttpRequestException>(Open);
    }

    // Every call has its own context, as every HTTP request does.
    private async Task<PaymentStart> Open()
    {
        await using var db = database.CreateBankContext();
        return await new BankPayments(new BankRequestStore(db, _clock), Client(), _clock).Open(_payment, "CARD", CancellationToken.None);
    }

    private BankClient Client() => new(
        new HttpClient(_bank, disposeHandler: false) { BaseAddress = new Uri("https://bank.test/") },
        Options.Create(new BankOptions { BaseUrl = "https://bank.test", KeyId = "psp-001-test", Secret = Secret }),
        _clock);

    private sealed record SentRequest(string Address, string Body, string KeyId, string Timestamp, string Signature);

    private sealed class FakeBank : HttpMessageHandler
    {
        public Queue<(HttpStatusCode Status, string Body)> Answers { get; } = new();

        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string Header(string name) => request.Headers.GetValues(name).Single();
            Requests.Add(new SentRequest(
                $"{request.Method} {request.RequestUri}", request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct),
                Header("X-Key-Id"), Header("X-Timestamp"), Header("X-Signature")));

            var (status, body) = Answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
