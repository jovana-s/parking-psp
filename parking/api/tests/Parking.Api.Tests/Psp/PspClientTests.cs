using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Infrastructure.Psp;

namespace Parking.Api.Tests.Psp;

public sealed class PspClientTests
{
    // The test vector from the merchant–PSP API contract. The PSP has its own implementation and its own test
    // with the same values, so both sides compute the same signature only if both give exactly these.
    private const string Secret = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8=";
    private const string Body =
        """{"merchantOrderId":"4f1c2b9e8d7a4c3b9e1f2a3b4c5d6e7f","amount":110.00,"currency":"RSD","merchantTimestamp":"2026-12-18T13:29:58.004Z","expiresAt":"2026-12-18T13:40:00.000Z"}""";
    private const string Signature = "YMGhFGEdfMesLaOR2ylW4EnGHpYfDy2Hgu6/YV1WVFo=";

    private static readonly DateTimeOffset SignedAt = DateTimeOffset.FromUnixTimeSeconds(1797600600);

    [Fact]
    public void The_contract_test_vector_gives_exactly_the_expected_signature()
    {
        var canonical = RequestSigner.CanonicalString("POST", "/api/v1/transactions", "1797600600", Encoding.UTF8.GetBytes(Body));

        Assert.Equal(
            "POST\n/api/v1/transactions\n1797600600\nf8f3707051d6b7b7b72ca9a0810604a41738ea85500d882cac1f352ddc742b55",
            canonical);
        Assert.Equal(Signature, RequestSigner.Sign(Convert.FromBase64String(Secret), canonical));
    }

    [Fact]
    public async Task An_order_is_sent_exactly_as_the_contract_example_and_signed()
    {
        var psp = new RecordingPsp(HttpStatusCode.Created,
            """{"transactionId":"0b7e5c1a-2f3d-4e6a-9b8c-7d6e5f4a3b2c","paymentUrl":"http://psp.test/pay/abc","status":"INITIATED"}""");

        var payment = await Client(psp).InitiatePayment(ContractOrder(), CancellationToken.None);

        // Same body, path and time as the contract example, so the signature must be the contract's.
        var request = psp.Request!;
        Assert.Equal("http://psp.test/api/v1/transactions", request.RequestUri!.ToString());
        Assert.Equal(Body, psp.Body);
        Assert.Equal("4f1c2b9e8d7a4c3b9e1f2a3b4c5d6e7f", Header(request, "Idempotency-Key"));
        Assert.Equal("parking-001-test", Header(request, RequestSigner.KeyIdHeader));
        Assert.Equal("1797600600", Header(request, RequestSigner.TimestampHeader));
        Assert.Equal(Signature, Header(request, RequestSigner.SignatureHeader));
        Assert.Equal(new PspPayment("0b7e5c1a-2f3d-4e6a-9b8c-7d6e5f4a3b2c", "http://psp.test/pay/abc"), payment);
    }

    [Fact]
    public async Task A_refusal_from_the_PSP_is_an_error_with_its_code()
    {
        var psp = new RecordingPsp((HttpStatusCode)422, """{"status":422,"code":"deadline_passed"}""");

        var error = await Assert.ThrowsAsync<PspException>(() => Client(psp).InitiatePayment(ContractOrder(), CancellationToken.None));

        Assert.Equal(422, error.StatusCode);
        Assert.Equal("deadline_passed", error.Code);
    }

    private static PaymentRequest ContractOrder() => new(
        "4f1c2b9e8d7a4c3b9e1f2a3b4c5d6e7f",
        110.00m,
        "RSD",
        new DateTime(2026, 12, 18, 13, 29, 58, 4, DateTimeKind.Utc),
        new DateTime(2026, 12, 18, 13, 40, 0, DateTimeKind.Utc));

    private static PspClient Client(RecordingPsp psp) => new(
        new HttpClient(psp) { BaseAddress = new Uri("http://psp.test/") },
        Options.Create(new PspOptions { BaseUrl = "http://psp.test", KeyId = "parking-001-test", Secret = Secret }),
        new FakeTimeProvider(SignedAt),
        NullLogger<PspClient>.Instance);

    private static string Header(HttpRequestMessage request, string name) => Assert.Single(request.Headers.GetValues(name));

    /// <summary>Plays the PSP: keeps what was sent and answers with a fixed response.</summary>
    private sealed class RecordingPsp(HttpStatusCode status, string response) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new HttpResponseMessage(status) { Content = new StringContent(response, Encoding.UTF8, "application/json") };
        }
    }
}
