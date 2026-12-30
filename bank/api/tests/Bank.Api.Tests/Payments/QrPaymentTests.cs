using System.Net;
using Bank.Api.Common;
using Bank.Api.Features.Payments;
using Bank.Api.Features.Registration;
using Bank.Api.Infrastructure.ExchangeRates;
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

/// <summary>The PSP opens a QR payment and the customer sees the code. The exchange rate API is replaced, the rest is real.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class QrPaymentTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FakeRateApi _rateApi = new();
    private readonly string _merchantId = $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private Guid _pspClientId;
    private int _stan;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            TestKeys.Configure(host);
            host.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(_clock);
                services.AddHttpClient<ExchangeRateClient>().ConfigurePrimaryHttpMessageHandler(() => _rateApi);
            });
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        await using var scope = _factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RegisterPspHandler>().Handle(
            new RegisterPspCommand(_merchantId, "Test PSP", "https://psp.test/callback", "https://psp.test/return"), CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(_merchantId, "Online parking", _merchantId, "RSD"), CancellationToken.None);
        await using var db = database.CreateContext();
        _pspClientId = await db.PspClients.Where(p => p.PspId == _merchantId).Select(p => p.Id).SingleAsync();

        // The rates are shared by all payments, so every test starts without them.
        await db.QrPayments.ExecuteDeleteAsync();
        await db.ExchangeRates.ExecuteDeleteAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task The_customer_sees_a_code_that_pays_the_merchant_and_no_card_form()
    {
        var paymentId = (await Open(110m, "RSD")).Value.Payment.PaymentId;

        var page = await _client.GetAsync($"/pay/{paymentId}");
        var html = await page.Content.ReadAsStringAsync();

        Assert.Contains("<svg", html);
        Assert.Contains("110,00 RSD", html);
        Assert.DoesNotContain("<form", html);
        Assert.Equal("3", page.Headers.GetValues("Refresh").Single()); // looks for the outcome

        var saved = await Load(paymentId);
        Assert.True(IpsQrCode.TryParse(saved.IpsText, out var code, out _));
        await using var db = database.CreateContext();
        var account = await db.Merchants.Where(m => m.MerchantId == _merchantId).Select(m => m.Account.AccountNumber).SingleAsync();
        Assert.Equal(new IpsQrCode(account, "Online parking", 110m, "221", saved.Reference), code);
        Assert.Equal(0, _rateApi.Calls);

        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.DoesNotContain("<svg", await _client.GetStringAsync($"/pay/{paymentId}"));
    }

    [Fact]
    public async Task An_amount_in_euros_is_converted_once_and_does_not_follow_the_rate()
    {
        var first = (await Open(2.50m, "EUR")).Value.Payment.PaymentId;

        // The next payment uses the saved rate, and the one after an hour reads the new one.
        _rateApi.Rate = 200m;
        var second = (await Open(2.50m, "EUR")).Value.Payment.PaymentId;
        _clock.Advance(TimeSpan.FromHours(1));
        var third = (await Open(2.50m, "EUR")).Value.Payment.PaymentId;

        Assert.Equal([293.65m, 293.65m, 500m], [(await Load(first)).AmountRsd, (await Load(second)).AmountRsd, (await Load(third)).AmountRsd]);
        Assert.Equal(2, _rateApi.Calls);
        var html = await _client.GetStringAsync($"/pay/{third}");
        Assert.Contains("2,50 EUR", html);
        Assert.Contains("500,00 RSD", html);
        Assert.Contains("200,0000", html);
    }

    [Fact]
    public async Task Without_the_api_a_saved_rate_is_used_for_a_day_and_then_the_payment_is_refused()
    {
        await Open(1m, "EUR");
        _rateApi.IsDown = true;

        _clock.Advance(TimeSpan.FromHours(23));
        Assert.True((await Open(1m, "EUR")).IsSuccess);
        _clock.Advance(TimeSpan.FromHours(1));

        Assert.Equal("exchange_rate_unavailable", (await Open(1m, "EUR")).Error?.Code);
        await using var db = database.CreateContext();
        Assert.Equal(2, await db.PaymentRequests.CountAsync(p => db.Merchants.Any(m => m.Id == p.MerchantRef && m.MerchantId == _merchantId)));
    }

    private async Task<Result<OpenPaymentResult>> Open(decimal amount, string currency)
    {
        var now = _clock.GetUtcNow();
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<OpenPaymentHandler>().Handle(_pspClientId,
            new OpenPaymentCommand(_merchantId, (++_stan).ToString("D6"), now, amount, currency, "QR", now.AddMinutes(10)), CancellationToken.None);
    }

    private async Task<QrPayment> Load(string paymentId)
    {
        await using var db = database.CreateContext();
        return await db.QrPayments.SingleAsync(q => db.PaymentRequests.Any(p => p.Id == q.PaymentRequestId && p.PaymentId == paymentId));
    }

    private sealed class FakeRateApi : HttpMessageHandler
    {
        public decimal Rate { get; set; } = 117.4581m;
        public bool IsDown { get; set; }
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("https://kurs.resenje.org/api/v1/currencies/eur/rates/today", request.RequestUri?.AbsoluteUri);
            return Task.FromResult(IsDown
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(FormattableString.Invariant($$"""{"code":"EUR","date":"2026-12-30","parity":1,"exchange_middle":{{Rate}}}""")),
                });
        }
    }
}
