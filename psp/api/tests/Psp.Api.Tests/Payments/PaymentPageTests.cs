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
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Features.Merchants;
using Psp.Api.Features.Payments;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.Payments;

/// <summary>The customer's side: a merchant opens a transaction, and the customer opens its payment page.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class PaymentPageTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
    private const string CardSettings = """{"bankMerchantId":"BANK-MERCH-TEST"}""";

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FakePaymentPlugin _card = new("CARD");
    private readonly LogCollector _logs = new();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private IssuedApiKey _key = null!;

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
                services.RemoveWorkers();
                services.AddSingleton<ILoggerProvider>(_logs);
                services.RemoveAll<IPaymentMethodPlugin>();
                services.AddSingleton<IPaymentMethodPlugin>(_card);
                services.AddSingleton<IPaymentMethodPlugin>(new FakePaymentPlugin("QR_IPS"));
            });
        });
        _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        await using var scope = _factory.Services.CreateAsyncScope();
        var registered = await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(
                $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant(), "Online parking", "https://merchant.test/success",
                "https://merchant.test/failed", "https://merchant.test/error", "https://merchant.test/webhook",
                [new PaymentMethodSubscription("CARD", CardSettings)]),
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

    [Fact]
    public async Task A_form_shown_by_one_instance_can_be_sent_to_another()
    {
        var (orderId, paymentPath) = await OpenTransaction();
        await using var otherInstance = _factory.WithWebHostBuilder(_ => { });
        var page = await _client.GetAsync(paymentPath);
        var html = await page.Content.ReadAsStringAsync();

        var request = new HttpRequestMessage(HttpMethod.Post, paymentPath)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["method"] = "CARD",
                ["__RequestVerificationToken"] = FormToken(html),
            }),
        };
        request.Headers.Add("Cookie", page.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0]));
        var response = await otherInstance
            .CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = false })
            .SendAsync(request);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(TransactionStatus.AwaitingPayment, (await LoadTransaction(orderId)).Status);

        // The shared keys are in the database only encrypted.
        await using var db = database.CreateContext();
        var keys = await db.DataProtectionKeys.ToListAsync();
        Assert.NotEmpty(keys);
        Assert.All(keys, key =>
        {
            Assert.Contains("<encryptedSecret", key.Xml);
            Assert.DoesNotContain("<masterKey", key.Xml);
        });
    }

    [Fact]
    public async Task The_customer_goes_to_the_place_the_plugin_gives_also_after_a_repeated_choice()
    {
        var (orderId, paymentPath) = await OpenTransaction();
        var antiforgeryToken = await OpenForm(paymentPath);
        var started = new List<PaymentContext>();
        _card.OnStart = payment =>
        {
            started.Add(payment);
            return PaymentStart.RedirectTo(new Uri("https://bank.test/pay/123"));
        };

        var first = await Submit(paymentPath, "CARD", antiforgeryToken);
        var repeated = await Submit(paymentPath, "CARD", antiforgeryToken);

        Assert.Equal(HttpStatusCode.SeeOther, first.StatusCode);
        Assert.Equal("https://bank.test/pay/123", first.Headers.Location?.OriginalString);
        Assert.Equal("https://bank.test/pay/123", repeated.Headers.Location?.OriginalString);

        // The plug-in gets the stored amount and its own decrypted settings, the same both times.
        var transaction = await LoadTransaction(orderId);
        var expected = new PaymentContext(transaction.Id, 110.00m, "RSD", Now.AddMinutes(10).UtcDateTime, CardSettings);
        Assert.Equal([expected, expected], started);
    }

    [Fact]
    public async Task After_a_failing_plugin_the_payment_waits_and_can_be_continued()
    {
        var (orderId, paymentPath) = await OpenTransaction();
        _card.OnStart = _ => throw new HttpRequestException("The bank is down.");

        var response = await ChooseMethod(paymentPath, "CARD");

        Assert.Equal(paymentPath, response.Headers.Location?.OriginalString);
        Assert.Equal(TransactionStatus.AwaitingPayment, (await LoadTransaction(orderId)).Status);
        Assert.Contains(Text("Continue"), await _client.GetStringAsync(paymentPath));
    }

    [Fact]
    public async Task A_final_refusal_ends_the_payment_and_the_customer_can_go_back_to_the_merchant()
    {
        var (orderId, paymentPath) = await OpenTransaction();
        _card.OnStart = _ => PaymentStart.Rejected("The bank refused the payment: merchant_inactive.");

        await ChooseMethod(paymentPath, "CARD");

        var transaction = await LoadTransaction(orderId);
        Assert.Equal(TransactionStatus.Error, transaction.Status);
        Assert.Contains(transaction.Events, e => e is { ToStatus: TransactionStatus.Error, Details: "The bank refused the payment: merchant_inactive." });
        await using var db = database.CreateContext();
        Assert.Contains("\"status\":\"ERROR\"", (await db.WebhookMessages.SingleAsync(m => m.TransactionId == transaction.Id)).Payload);
        Assert.Contains($"https://merchant.test/error?merchantOrderId={orderId}", await _client.GetStringAsync(paymentPath));
    }

    [Theory]
    [InlineData("amount = 1.00")]
    [InlineData("merchant_order_id = REVERSE(merchant_order_id)")]
    [InlineData("expires_at = DATE_ADD(expires_at, INTERVAL 1 DAY)")]
    [InlineData("amount = 1.00, amount_hmac = ''")]
    public async Task Nothing_is_paid_when_the_transaction_was_changed_in_the_database(string change)
    {
        var (_, paymentPath) = await OpenTransaction();
        var formToken = await OpenForm(paymentPath);
        var started = false;
        _card.OnStart = _ =>
        {
            started = true;
            return PaymentStart.Unavailable;
        };

        await ChangeInDatabase(paymentPath, change);
        await Submit(paymentPath, "CARD", formToken);

        Assert.False(started);
        Assert.Contains(Text("Error"), await _client.GetStringAsync(paymentPath));
    }

    [Fact]
    public async Task A_payment_changed_after_the_method_was_chosen_cannot_be_continued()
    {
        var (_, paymentPath) = await OpenTransaction();
        await ChooseMethod(paymentPath, "CARD");
        var formToken = await OpenForm(paymentPath);
        var started = false;
        _card.OnStart = _ =>
        {
            started = true;
            return PaymentStart.Unavailable;
        };

        await ChangeInDatabase(paymentPath, "amount = 1.00");
        await Submit(paymentPath, "CARD", formToken);

        Assert.False(started);
    }

    [Fact]
    public async Task The_key_to_the_payment_page_is_never_logged()
    {
        var (_, paymentPath) = await OpenTransaction();
        _card.OnStart = _ => throw new HttpRequestException("The payment service is down.");

        await _client.GetAsync(paymentPath);
        await ChooseMethod(paymentPath, "CARD");

        var token = paymentPath.Split('/')[^1];
        Assert.NotEmpty(_logs.Messages);
        Assert.DoesNotContain(_logs.Messages, message => message.Contains(token));
    }

    [Fact]
    public async Task The_key_to_the_payment_page_is_not_logged_when_the_page_fails()
    {
        await using var broken = _factory.WithWebHostBuilder(host =>
            host.UseSetting("ConnectionStrings:Default", "Server=127.0.0.1;Port=1;Database=x;User=x;Password=x;"));

        var response = await broken.CreateClient().GetAsync("/pay/secret-token-123");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Contains(_logs.Messages, message => message.Contains("failed with status 500"));
        Assert.DoesNotContain(_logs.Messages, message => message.Contains("secret-token-123"));
    }

    [Fact]
    public async Task A_method_is_available_only_with_a_plugin_that_accepts_the_currency()
    {
        var (orderId, _) = await OpenTransaction();
        var clientId = (await LoadTransaction(orderId)).ClientId;
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PspDbContext>();

        Assert.Single(await new AvailablePaymentMethods(db, [_card]).For(clientId, "RSD", CancellationToken.None));
        Assert.Empty(await new AvailablePaymentMethods(db, [_card]).For(clientId, "EUR", CancellationToken.None));
        Assert.Empty(await new AvailablePaymentMethods(db, []).For(clientId, "RSD", CancellationToken.None));
    }

    /// <summary>What someone with access to the database could do, past all rules in the code.</summary>
    private async Task ChangeInDatabase(string paymentPath, string change)
    {
        await using var db = database.CreateContext();
#pragma warning disable EF1002 // The change comes from the test itself.
        var rows = await db.Database.ExecuteSqlRawAsync(
            $"UPDATE transactions SET {change} WHERE payment_token = {{0}}", paymentPath.Split('/')[^1]);
#pragma warning restore EF1002
        Assert.Equal(1, rows);
    }

    /// <summary>Opens the page and submits its form, as the browser does.</summary>
    private async Task<HttpResponseMessage> ChooseMethod(string paymentPath, string method, bool withAntiforgeryToken = true) =>
        await Submit(paymentPath, method, withAntiforgeryToken ? await OpenForm(paymentPath) : null);

    /// <summary>Opens the page; the browser keeps the antiforgery cookie, and the form carries the matching token.</summary>
    private async Task<string> OpenForm(string paymentPath)
    {
        return FormToken(await _client.GetStringAsync(paymentPath));
    }

    private static string FormToken(string html) =>
        Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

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
