using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Features.Merchants;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.Domain;

namespace Psp.Api.Tests.Payments;

/// <summary>The customer's side: a merchant opens a transaction, and the customer opens its payment page.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PaymentPageTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private IssuedApiKey _key = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            host.UseSetting("SecretEncryption:CurrentKeyId", TestKeys.CurrentKeyId);
            host.UseSetting($"SecretEncryption:Keys:{TestKeys.CurrentKeyId}", TestKeys.MasterKey);
            host.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(_clock));
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        await using var scope = _factory.Services.CreateAsyncScope();
        var registered = await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(
                $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant(), "Online parking", "https://merchant.test/success",
                "https://merchant.test/failed", "https://merchant.test/error", "https://merchant.test/webhook",
                [new PaymentMethodSubscription("CARD", "{}")]),
            CancellationToken.None);
        _key = registered.Value.ApiKey;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task The_customer_sees_the_merchant_the_amount_and_only_the_merchants_methods()
    {
        var (_, paymentPath) = await OpenTransaction();

        var response = await _client.GetAsync(paymentPath);
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Online parking", html);
        Assert.Contains("110,00 RSD", html);
        Assert.Contains(Text("Method_CARD"), html);
        Assert.DoesNotContain(Text("Method_QR_IPS"), html); // not subscribed
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
    }

    [Fact]
    public async Task An_unknown_address_is_not_found()
    {
        var response = await _client.GetAsync("/pay/not-a-real-token-1234567");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains(Text("NotFoundTitle"), await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task After_the_deadline_nothing_can_be_chosen_and_the_customer_goes_back_to_the_merchant()
    {
        var (orderId, paymentPath) = await OpenTransaction();
        _clock.Advance(TimeSpan.FromMinutes(11));

        var html = await (await _client.GetAsync(paymentPath)).Content.ReadAsStringAsync();

        Assert.Contains(Text("Expired"), html);
        Assert.DoesNotContain(Text("Method_CARD"), html);
        Assert.Contains($"https://merchant.test/failed?merchantOrderId={orderId}", html);
    }

    [Fact]
    public async Task Choosing_a_method_locks_it_and_the_page_shows_the_payment_in_progress()
    {
        var (orderId, paymentPath) = await OpenTransaction();

        var response = await ChooseMethod(paymentPath, "CARD");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(paymentPath, response.Headers.Location?.OriginalString);
        Assert.Contains(Text("InProgress"), await _client.GetStringAsync(paymentPath));

        var transaction = await LoadTransaction(orderId);
        Assert.Equal(TransactionStatus.AwaitingPayment, transaction.Status);
        Assert.NotNull(transaction.PaymentMethodId);
        Assert.Single(transaction.Events, e => e is { ToStatus: TransactionStatus.AwaitingPayment, Source: TransactionEventSource.Customer });
    }

    [Fact]
    public async Task Parallel_choices_of_the_same_payment_move_it_only_once()
    {
        var (orderId, paymentPath) = await OpenTransaction();

        var antiforgeryToken = await OpenForm(paymentPath);

        // A double (or fivefold) click on the same open page.
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Submit(paymentPath, "CARD", antiforgeryToken)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.Redirect, r.StatusCode));
        Assert.Single((await LoadTransaction(orderId)).Events, e => e.ToStatus == TransactionStatus.AwaitingPayment);
    }

    [Theory]
    [InlineData("QR_IPS", true)] // not subscribed: a changed form
    [InlineData("CARD", false)]  // no antiforgery token: sent from another site
    public async Task A_choice_that_is_not_allowed_changes_nothing(string method, bool withAntiforgeryToken)
    {
        var (orderId, paymentPath) = await OpenTransaction();

        await ChooseMethod(paymentPath, method, withAntiforgeryToken);

        Assert.Equal(TransactionStatus.Initiated, (await LoadTransaction(orderId)).Status);
    }

    /// <summary>Opens the page and submits its form, as the browser does.</summary>
    private async Task<HttpResponseMessage> ChooseMethod(string paymentPath, string method, bool withAntiforgeryToken = true) =>
        await Submit(paymentPath, method, withAntiforgeryToken ? await OpenForm(paymentPath) : null);

    /// <summary>Opens the page; the browser keeps the antiforgery cookie, and the form carries the matching token.</summary>
    private async Task<string> OpenForm(string paymentPath)
    {
        var html = await _client.GetStringAsync(paymentPath);
        return Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;
    }

    private Task<HttpResponseMessage> Submit(string paymentPath, string method, string? antiforgeryToken)
    {
        var form = new Dictionary<string, string> { ["method"] = method };
        if (antiforgeryToken is not null)
        {
            form["__RequestVerificationToken"] = antiforgeryToken;
        }

        return _client.PostAsync(paymentPath, new FormUrlEncodedContent(form));
    }

    private async Task<Transaction> LoadTransaction(string orderId)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<PspDbContext>().Transactions
            .Include(t => t.Events)
            .SingleAsync(t => t.MerchantOrderId == orderId);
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

    /// <summary>Opens a transaction the way a merchant does and returns the path of its payment page.</summary>
    private async Task<(string OrderId, string PaymentPath)> OpenTransaction()
    {
        var orderId = Guid.NewGuid().ToString("N");
        var body = JsonSerializer.SerializeToUtf8Bytes(new
        {
            merchantOrderId = orderId,
            amount = 110.00m,
            currency = "RSD",
            merchantTimestamp = Now,
            expiresAt = Now.AddMinutes(10),
        });
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds().ToString();
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/transactions") { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("Idempotency-Key", orderId);
        request.Headers.Add(RequestSignature.KeyIdHeader, _key.KeyId);
        request.Headers.Add(RequestSignature.TimestampHeader, timestamp);
        request.Headers.Add(RequestSignature.SignatureHeader, RequestSignature.Compute(
            Convert.FromBase64String(_key.Secret), RequestSignature.CanonicalString("POST", "/api/v1/transactions", timestamp, body)));

        var response = await _client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var paymentUrl = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("paymentUrl").GetString()!;
        return (orderId, new Uri(paymentUrl).PathAndQuery);
    }
}
