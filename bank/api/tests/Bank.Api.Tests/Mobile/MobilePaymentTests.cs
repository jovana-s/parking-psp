using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.Customers;
using Bank.Api.Features.Mobile;
using Bank.Api.Features.Payments;
using Bank.Api.Features.Refunds;
using Bank.Api.Features.Registration;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Mobile;

/// <summary>A customer signs in on the phone and pays a scanned QR code. The whole application runs, only the clock is replaced.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MobilePaymentTests(DatabaseFixture database) : IAsyncLifetime
{
    private const string Password = "a-made-up-password";

    // Starts at the real time, because the validation of tokens uses the real clock.
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly string _merchantId = NewId();
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _pspClientId;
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

        await Run((RegisterPspHandler h) => h.Handle(
            new RegisterPspCommand(_merchantId, "Test PSP", "http://127.0.0.1:1/callback", "https://psp.test/return"), CancellationToken.None));
        await Run((RegisterMerchantHandler h) => h.Handle(
            new RegisterMerchantCommand(_merchantId, "Online parking", _merchantId, "RSD"), CancellationToken.None));
        await using var db = database.CreateContext();
        _pspClientId = await db.PspClients.Where(p => p.PspId == _merchantId).Select(p => p.Id).SingleAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_scanned_code_shows_the_payment_and_a_confirmation_pays_it_from_the_customers_account()
    {
        var (phone, account) = await SignIn(balance: 500m);
        var (paymentId, qrText) = await OpenPayment(110m);

        var scanned = await Read<ScannedPayment>(await Scan(phone, qrText));
        Assert.Equal(("Online parking", 110m, account, 500m), (scanned.MerchantName, scanned.AmountRsd, scanned.AccountNumber, scanned.AvailableRsd));
        await AssertReserved(account, 0m); // scanning alone charges nothing

        var paid = await Read<QrPaymentResult>(await Pay(phone, qrText));

        Assert.Equal(("APPROVED", null, 110m), (paid.Status, paid.DeclineReason, paid.AmountRsd));
        await AssertReserved(account, 110m);
        await using var db = database.CreateContext();
        var outcome = await db.BankTransactions.SingleAsync(t => t.GlobalTransactionId == paid.GlobalTransactionId);
        Assert.Equal((BankTransactionStatus.Approved, null, paid.DecidedAt), (outcome.Status, outcome.CardId, outcome.AcquirerTimestamp));
        Assert.Contains("Plaćanje je uspešno", await _factory.CreateClient().GetStringAsync($"/pay/{paymentId}"));

        // The answer was lost and the customer confirms again: the same outcome. For anybody else the payment is finished.
        Assert.Equal(paid, await Read<QrPaymentResult>(await Pay(phone, qrText)));
        var (otherPhone, otherAccount) = await SignIn(balance: 500m);
        await AssertRefused(HttpStatusCode.Conflict, "payment_finished", await Pay(otherPhone, qrText));
        await AssertReserved(account, 110m);
        await AssertReserved(otherAccount, 0m);
    }

    [Fact]
    public async Task A_payment_in_euros_is_charged_and_refunded_in_dinars_but_the_psp_sees_euros()
    {
        await using (var db = database.CreateContext())
        {
            db.ExchangeRates.Add(new ExchangeRate
            {
                Id = Guid.NewGuid(), BaseCurrency = "EUR", QuoteCurrency = "RSD", Rate = 117m, Source = "test", FetchedAt = _clock.GetUtcNow().UtcDateTime.AddTicks(1),
            });
            await db.SaveChangesAsync();
        }

        var (phone, account) = await SignIn(balance: 500m);
        var (_, qrText) = await OpenPayment(2m, "EUR");

        var paid = await Read<QrPaymentResult>(await Pay(phone, qrText));

        Assert.Equal(234m, paid.AmountRsd);
        await AssertReserved(account, 234m);

        var refund = await Run((RefundPaymentHandler h) => h.Handle(_pspClientId, Guid.NewGuid().ToString(),
            new RefundPaymentCommand(paid.GlobalTransactionId, 2m, "EUR", "SERVICE_NOT_PROVIDED"), CancellationToken.None));
        Assert.True(refund.IsSuccess);
        await AssertReserved(account, 0m);
    }

    [Fact]
    public async Task Simultaneous_confirmations_by_two_customers_charge_only_one_of_them_once()
    {
        var (first, firstAccount) = await SignIn(balance: 500m);
        var (second, secondAccount) = await SignIn(balance: 500m);
        var (_, qrText) = await OpenPayment(110m);

        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(i => Pay(i % 2 == 0 ? first : second, qrText)));

        Assert.Equal(4, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
        Assert.Equal(4, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        await using var db = database.CreateContext();
        var reserved = await db.Accounts.Where(a => a.AccountNumber == firstAccount || a.AccountNumber == secondAccount).Select(a => a.Reserved).ToListAsync();
        Assert.Equal([0m, 110m], reserved.Order());
    }

    [Fact]
    public async Task Without_enough_money_the_payment_is_declined_and_the_attempt_is_used()
    {
        var (phone, account) = await SignIn(balance: 109.99m);
        var (_, qrText) = await OpenPayment(110m);

        var answer = await Read<QrPaymentResult>(await Pay(phone, qrText));

        Assert.Equal(("DECLINED", "insufficient_funds"), (answer.Status, answer.DeclineReason));
        await AssertReserved(account, 0m);
        var (richPhone, _) = await SignIn(balance: 500m);
        await AssertRefused(HttpStatusCode.Conflict, "payment_finished", await Scan(richPhone, qrText));
    }

    [Fact]
    public async Task A_changed_unknown_or_expired_code_charges_nothing()
    {
        var (phone, account) = await SignIn(balance: 500m);
        var (_, qrText) = await OpenPayment(110m);
        var ofAnotherBank = IpsQrCode.Create(AccountNumber.Create(1), "Shop", 110m, PaymentReference.Create("12345")).ToText();

        await AssertRefused(HttpStatusCode.UnprocessableEntity, "qr_code_changed", await Pay(phone, qrText.Replace("RSD110,00", "RSD11,00")));
        await AssertRefused(HttpStatusCode.NotFound, "unknown_payment", await Pay(phone, ofAnotherBank));
        await AssertRefused(HttpStatusCode.BadRequest, "invalid_qr_code", await Pay(phone, "https://example.test"));

        _clock.Advance(TimeSpan.FromMinutes(10));
        await AssertRefused(HttpStatusCode.UnprocessableEntity, "payment_expired", await Scan(phone, qrText));
        await AssertRefused(HttpStatusCode.UnprocessableEntity, "payment_expired", await Pay(phone, qrText));
        await AssertReserved(account, 0m);
    }

    [Fact]
    public async Task After_five_wrong_passwords_even_the_correct_one_is_refused_for_half_an_hour()
    {
        var (username, _) = await RegisterCustomer(balance: 0m);

        // Sent at the same moment: every guess is still counted.
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Login(username, "a-wrong-password")));

        await AssertRefused(HttpStatusCode.Unauthorized, "invalid_credentials", await Login(username, Password));
        _clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(HttpStatusCode.OK, (await Login(username.ToUpperInvariant(), Password)).StatusCode);
    }

    [Fact]
    public async Task Only_a_signed_in_customer_can_pay_and_a_customers_token_does_not_open_the_psp_endpoints()
    {
        var (phone, _) = await SignIn(balance: 500m);
        var (_, qrText) = await OpenPayment(110m);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Pay(_factory.CreateClient(), qrText)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.PostAsJsonAsync("/api/v1/refunds", new { })).StatusCode);
    }

    private static Task<HttpResponseMessage> Scan(HttpClient phone, string qrText) => phone.PostAsJsonAsync("/api/v1/mobile/qr-payments/scan", new { qrText });

    private static Task<HttpResponseMessage> Pay(HttpClient phone, string qrText) => phone.PostAsJsonAsync("/api/v1/mobile/qr-payments/pay", new { qrText });

    private Task<HttpResponseMessage> Login(string username, string password) =>
        _factory.CreateClient().PostAsJsonAsync("/api/v1/mobile/login", new { username, password });

    private async Task<(HttpClient Phone, string AccountNumber)> SignIn(decimal balance)
    {
        var (username, accountNumber) = await RegisterCustomer(balance);
        var login = await Read<LoginResponse>(await Login(username, Password));
        var phone = _factory.CreateClient();
        phone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return (phone, accountNumber);
    }

    private async Task<(string Username, string AccountNumber)> RegisterCustomer(decimal balance)
    {
        var account = (await Run((OpenAccountHandler h) => h.Handle(new OpenAccountCommand("RSD", balance), CancellationToken.None))).Value;
        var customer = (await Run((RegisterCustomerHandler h) => h.Handle(
            new RegisterCustomerCommand(NewId(), "Ana Anic", Password, account.AccountNumber), CancellationToken.None))).Value;
        return (customer.Username, customer.AccountNumber);
    }

    private async Task<(string PaymentId, string QrText)> OpenPayment(decimal amount, string currency = "RSD")
    {
        var now = _clock.GetUtcNow();
        var paymentId = (await Run((OpenPaymentHandler h) => h.Handle(_pspClientId,
            new OpenPaymentCommand(_merchantId, (++_stan).ToString("D6"), now, amount, currency, "QR", now.AddMinutes(10)), CancellationToken.None)))
            .Value.Payment.PaymentId;
        await using var db = database.CreateContext();
        return (paymentId, await db.QrPayments
            .Where(q => db.PaymentRequests.Any(p => p.Id == q.PaymentRequestId && p.PaymentId == paymentId))
            .Select(q => q.IpsText).SingleAsync());
    }

    private async Task<TResult> Run<THandler, TResult>(Func<THandler, Task<TResult>> action) where THandler : notnull
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<THandler>());
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task AssertRefused(HttpStatusCode status, string code, HttpResponseMessage response)
    {
        Assert.Equal((status, code), (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()));
    }

    private async Task AssertReserved(string accountNumber, decimal expected)
    {
        await using var db = database.CreateContext();
        var account = await db.Accounts.SingleAsync(a => a.AccountNumber == accountNumber);
        Assert.Equal(expected, account.Reserved);
        Assert.Equal(expected, await db.Holds.Where(h => h.AccountId == account.Id && h.Status == HoldStatus.Active).SumAsync(h => h.Amount));
    }

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
}
