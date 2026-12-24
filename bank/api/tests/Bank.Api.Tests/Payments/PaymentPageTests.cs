using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Bank.Api.Features.Registration;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Payments;

/// <summary>The customer's side: the PSP opened a payment, and the customer enters the card data on the bank's page.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PaymentPageTests(DatabaseFixture database) : IAsyncLifetime
{
    private const string Pan = "4111 1111 1111 1111";
    private const string Cvv = "739";
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly LogCollector _logs = new();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private string _paymentId = null!;

    private string PagePath => $"/pay/{_paymentId}";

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
                services.AddSingleton<ILoggerProvider>(_logs);
            });
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        _paymentId = await OpenPayment();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task The_customer_sees_the_merchant_the_fixed_amount_and_the_accepted_cards()
    {
        var response = await _client.GetAsync(PagePath);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Online parking", html);
        Assert.Contains("110,00 RSD", html);
        // The amount is only shown: the form has no field for it.
        Assert.Equal(["Cvv", "Expiry", "HolderName", "Pan", "__RequestVerificationToken"],
            Regex.Matches(html, "<input[^>]* name=\"([^\"]+)\"").Select(m => m.Groups[1].Value).Order(StringComparer.Ordinal));

        foreach (var file in new[] { "/pay.js", "/pay.css", "/cards/visa.svg", "/cards/mastercard.svg", "/cards/dina.svg" })
        {
            Assert.Contains(file, html);
            Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync(file)).StatusCode);
        }
    }

    [Fact]
    public async Task The_page_is_not_cached_framed_or_open_to_foreign_scripts()
    {
        var headers = (await _client.GetAsync(PagePath)).Headers;

        Assert.True(headers.CacheControl?.NoStore);
        Assert.Equal("no-referrer", headers.GetValues("Referrer-Policy").Single());
        var policy = headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("default-src 'none'; script-src 'self';", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
    }

    [Fact]
    public async Task An_unknown_address_is_not_found()
    {
        var response = await _client.GetAsync("/pay/not-a-real-payment-123");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(Text("NotFoundTitle"), await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_typing_mistake_returns_the_form_without_card_data_and_does_not_use_the_attempt()
    {
        var html = await (await Submit(expiry: "13/29")).Content.ReadAsStringAsync();

        Assert.Matches($"id=\"expiry-error\">{Regex.Escape(Text("ExpiryError"))}", html); // shown
        Assert.Matches("id=\"pan-error\" hidden", html);
        Assert.Contains("value=\"Ana Anic\"", html); // typed again only what is sensitive
        AssertNoCardData(html);
        Assert.Equal(PaymentRequestStatus.Created, await Status());
    }

    [Fact]
    public async Task After_an_attempt_the_customer_is_sent_back_to_the_page_with_the_outcome()
    {
        var response = await Submit(); // a correctly written number of a card that does not exist

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(PagePath, response.Headers.Location?.OriginalString);
        var page = await _client.GetAsync(PagePath);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains(Text("Declined"), html);
        Assert.DoesNotContain("<form", html);

        // The browser goes on to the address the PSP registered, which does not say how the payment ended.
        Assert.Equal($"3; url=https://psp.test/return?paymentId={_paymentId}", page.Headers.GetValues("Refresh").Single());
    }

    [Fact]
    public async Task After_the_deadline_there_is_no_form_and_a_late_form_is_not_accepted()
    {
        var antiforgeryToken = await OpenForm();
        _clock.Advance(TimeSpan.FromMinutes(10));

        var late = await Submit(antiforgeryToken: antiforgeryToken);
        var html = await _client.GetStringAsync(PagePath);

        Assert.Equal(HttpStatusCode.Redirect, late.StatusCode);
        Assert.Equal(PagePath, late.Headers.Location?.OriginalString);
        Assert.Contains(Text("Expired"), html);
        Assert.DoesNotContain("<form", html);
    }

    [Fact]
    public async Task A_form_sent_from_another_site_is_refused()
    {
        var response = await Submit(antiforgeryToken: "");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Card_data_and_the_payment_address_are_never_logged()
    {
        await Submit(expiry: "x");
        await Submit(antiforgeryToken: "");
        await Submit();

        Assert.NotEmpty(_logs.Messages);
        Assert.All(_logs.Messages, message =>
        {
            AssertNoCardData(message);
            Assert.DoesNotContain(_paymentId, message);
        });
    }

    [Fact]
    public async Task The_payment_address_is_not_logged_when_the_page_fails()
    {
        await using var broken = _factory.WithWebHostBuilder(host =>
            host.UseSetting("ConnectionStrings:Default", "Server=127.0.0.1;Port=1;Database=x;User=x;Password=x;"));

        var response = await broken.CreateClient().GetAsync(PagePath);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(_logs.Messages, message => message.Contains("failed with status 500"));
        Assert.DoesNotContain(_logs.Messages, message => message.Contains(_paymentId));
    }

    private static void AssertNoCardData(string text)
    {
        Assert.DoesNotContain(Pan, text);
        Assert.DoesNotContain(Pan.Replace(" ", ""), text);
        Assert.DoesNotContain($"\"{Cvv}\"", text);
        Assert.DoesNotContain($"Cvv={Cvv}", text);
    }

    /// <summary>Opens the page; the browser keeps the antiforgery cookie, and the form carries the matching token.</summary>
    private async Task<string> OpenForm()
    {
        var html = await _client.GetStringAsync(PagePath);
        return Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
    }

    private async Task<HttpResponseMessage> Submit(string expiry = "12/29", string? antiforgeryToken = null) =>
        await _client.PostAsync(PagePath, new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Pan"] = Pan,
            ["HolderName"] = "Ana Anic",
            ["Expiry"] = expiry,
            ["Cvv"] = Cvv,
            ["__RequestVerificationToken"] = antiforgeryToken ?? await OpenForm(),
        }));

    private async Task<PaymentRequestStatus> Status()
    {
        await using var db = database.CreateContext();
        return (await db.PaymentRequests.SingleAsync(p => p.PaymentId == _paymentId)).Status;
    }

    private async Task<string> OpenPayment()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var (pspId, merchantId) = (NewId(), NewId());
        await scope.ServiceProvider.GetRequiredService<RegisterPspHandler>().Handle(
            new RegisterPspCommand(pspId, "Test PSP", "https://psp.test/callback", "https://psp.test/return"), CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(merchantId, "Online parking", pspId, "RSD"), CancellationToken.None);

        await using var db = database.CreateContext();
        var merchantRef = await db.Merchants.Where(m => m.MerchantId == merchantId).Select(m => m.Id).SingleAsync();
        var payment = PaymentRequest.Create(RandomNumberGenerator.GetHexString(22), merchantRef, "000001", Now.UtcDateTime,
            110.00m, "RSD", PayMethod.Card, Now.AddMinutes(10).UtcDateTime, Now.UtcDateTime);
        db.PaymentRequests.Add(payment);
        await db.SaveChangesAsync();
        return payment.PaymentId;
    }

    /// <summary>A text of the page as the customer sees it, read from the translation file (Serbian is the default).</summary>
    private string Text(string key)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("sr-Latn");
            return _factory.Services.GetRequiredService<IStringLocalizer<PageText>>()[key];
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
}
