using System.Net;
using System.Text;
using Bank.Api.Features.Callbacks;
using Bank.Api.Features.Registration;
using Bank.Api.Infrastructure.Security;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Callbacks;

/// <summary>Telling the PSP how a payment ended. The PSP is replaced by <see cref="FakePsp"/>, the database is real.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class CallbackSenderTests(DatabaseFixture database)
{
    private static readonly DateTime Now = new(2026, 12, 24, 10, 0, 0, 123, DateTimeKind.Utc);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(Now));
    private readonly SecretProtector _protector = TestKeys.Protector();
    private readonly FakePsp _psp = new();
    private string _pspId = null!;
    private string _merchantId = null!;
    private byte[] _secret = null!;

    [Fact]
    public async Task The_outcome_is_sent_as_in_the_contract_and_signed_with_the_callback_secret()
    {
        var (payment, outcome) = await FinishPayment(DeclineReason.InsufficientFunds);

        Assert.True(await Send(outcome));

        var sent = Assert.Single(_psp.Requests);
        Assert.Equal("POST http://localhost:5102/bank/callbacks", sent.Address);
        Assert.Equal(
            $$"""{"eventId":"{{outcome.Id}}","merchantId":"{{_merchantId}}","stan":"000001","pspTimestamp":"2026-12-24T10:00:00.123Z","paymentId":"{{payment.PaymentId}}","status":"DECLINED","globalTransactionId":"{{outcome.GlobalTransactionId}}","acquirerTimestamp":"2026-12-24T10:00:00.123Z","amount":110.00,"currency":"RSD","declineReason":"insufficient_funds"}""",
            sent.Body);
        Assert.Equal(_pspId, sent.KeyId);
        Assert.True(RequestSignature.Matches(
            _secret, RequestSignature.CanonicalString("POST", "/bank/callbacks", sent.Timestamp, Encoding.UTF8.GetBytes(sent.Body)), sent.Signature));
    }

    [Fact]
    public async Task An_undelivered_outcome_is_sent_again_with_the_same_content_at_most_three_times()
    {
        var (_, outcome) = await FinishPayment(DeclineReason.CardBlocked);
        _psp.Answers.Enqueue(null); // no answer
        _psp.Answers.Enqueue(HttpStatusCode.ServiceUnavailable);
        Assert.True(await Send(outcome)); // the third attempt succeeds

        _psp.Answers.Enqueue(null);
        _psp.Answers.Enqueue(null);
        _psp.Answers.Enqueue(null);
        Assert.False(await Send(outcome));

        Assert.Equal(6, _psp.Requests.Count);
        Assert.Single(_psp.Requests.Select(r => r.Body).Distinct());
    }

    [Fact]
    public async Task A_refused_callback_is_not_repeated()
    {
        var (_, outcome) = await FinishPayment(DeclineReason.CardBlocked);
        _psp.Answers.Enqueue(HttpStatusCode.UnprocessableEntity);

        Assert.False(await Send(outcome));
        Assert.Single(_psp.Requests);
    }

    [Fact]
    public async Task In_a_container_the_psp_on_localhost_is_reached_through_the_host()
    {
        var (_, outcome) = await FinishPayment(DeclineReason.CardBlocked);

        await Send(outcome, localhostAlias: "host.docker.internal");

        Assert.Equal("POST http://host.docker.internal:5102/bank/callbacks", _psp.Requests.Single().Address);
    }

    private async Task<bool> Send(BankTransaction outcome, string? localhostAlias = null)
    {
        await using var db = database.CreateContext();
        var options = Options.Create(new CallbackOptions { RetryDelayMilliseconds = 0, LocalhostAlias = localhostAlias });
        return await new CallbackSender(new HttpClient(_psp), db, _protector, options, _clock, NullLogger<CallbackSender>.Instance)
            .Send(outcome.Id, CancellationToken.None);
    }

    private async Task<(PaymentRequest Payment, BankTransaction Outcome)> FinishPayment(DeclineReason declineReason)
    {
        (_pspId, _merchantId) = (NewId(), NewId());
        await using var db = database.CreateContext();
        var psp = await new RegisterPspHandler(db, _protector, _clock).Handle(
            new RegisterPspCommand(_pspId, "Test PSP", "http://localhost:5102/bank/callbacks", "http://localhost:5102/return"), CancellationToken.None);
        _secret = Convert.FromBase64String(psp.Value.CallbackSecret);
        await new RegisterMerchantHandler(db, _clock).Handle(
            new RegisterMerchantCommand(_merchantId, "Test merchant", _pspId, "RSD"), CancellationToken.None);

        var merchantRef = await db.Merchants.Where(m => m.MerchantId == _merchantId).Select(m => m.Id).SingleAsync();
        var payment = PaymentRequest.Create(Guid.NewGuid().ToString("N"), merchantRef, "000001", Now, 110.00m, "RSD", PayMethod.Card, Now.AddMinutes(10), Now);
        var outcome = BankTransaction.Create(payment, null, null, declineReason, Now);
        payment.Finish(approved: false, Now);
        db.AddRange(payment, outcome);
        await db.SaveChangesAsync();
        return (payment, outcome);
    }

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();

    private sealed record SentRequest(string Address, string Body, string KeyId, string Timestamp, string Signature);

    private sealed class FakePsp : HttpMessageHandler
    {
        /// <summary>Null means no answer. Without a prepared answer the PSP confirms the callback.</summary>
        public Queue<HttpStatusCode?> Answers { get; } = new();

        public List<SentRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            string Header(string name) => request.Headers.GetValues(name).Single();
            Requests.Add(new SentRequest($"{request.Method} {request.RequestUri}", await request.Content!.ReadAsStringAsync(ct),
                Header(RequestSignature.KeyIdHeader), Header(RequestSignature.TimestampHeader), Header(RequestSignature.SignatureHeader)));

            var answer = Answers.TryDequeue(out var prepared) ? prepared : HttpStatusCode.OK;
            return new HttpResponseMessage(answer ?? throw new HttpRequestException("Connection refused."));
        }
    }
}
