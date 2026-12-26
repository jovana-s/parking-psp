using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Features.Merchants;
using Psp.Api.Features.StatusChecks;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Api.Tests.Bank;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;
using Psp.BankIntegration;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Tests.StatusChecks;

/// <summary>The callback never arrives, so the PSP has to find out the outcome itself. The bank is a double, the rest is real.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class StatusCheckTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly FakeBankStatus _bank = new();
    private readonly string _bankMerchantId = $"BANK-{Guid.NewGuid():N}";
    private readonly string _globalId = Guid.NewGuid().ToString();
    private WebApplicationFactory<Program> _factory = null!;
    private Guid _clientId;
    private Guid _cardId;

    public async Task InitializeAsync()
    {
        _factory = CreateFactory(withWorker: false);
        await using var scope = _factory.Services.CreateAsyncScope();
        var merchantId = $"M-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
        await scope.ServiceProvider.GetRequiredService<RegisterMerchantHandler>().Handle(
            new RegisterMerchantCommand(merchantId, "Online parking", "https://merchant.test/success", "https://merchant.test/failed",
                "https://merchant.test/error", "https://merchant.test/webhook",
                [new PaymentMethodSubscription("CARD", $$"""{"bankMerchantId":"{{_bankMerchantId}}"}""")]),
            CancellationToken.None);
        var db = scope.ServiceProvider.GetRequiredService<PspDbContext>();
        _clientId = await db.Clients.Where(c => c.MerchantId == merchantId).Select(c => c.Id).SingleAsync();
        _cardId = await db.PaymentMethods.Where(m => m.Code == "CARD").Select(m => m.Id).SingleAsync();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task After_a_lost_callback_the_paid_transaction_still_succeeds()
    {
        var id = await CreateTransaction();
        BankSays("APPROVED");

        await RunChecks();
        Assert.Empty(AskedForThisMerchant()); // the callback still has time to arrive

        _clock.Advance(TimeSpan.FromMinutes(1));
        await RunChecks();
        _clock.Advance(TimeSpan.FromHours(1));
        await RunChecks();

        var transaction = await Load(id);
        Assert.Equal((TransactionStatus.Success, _globalId), (transaction.Status, transaction.GlobalTransactionId));
        Assert.Equal(Now.AddSeconds(30).UtcDateTime, transaction.AcquirerTimestamp);
        Assert.Single(transaction.Events, e => e is { ToStatus: TransactionStatus.Success, Source: TransactionEventSource.StatusCheck });
        Assert.Contains("\"SUCCESS\"", Assert.Single(await Webhooks(id)));
        Assert.Single(AskedForThisMerchant()); // a finished transaction is not asked about again
    }

    [Theory]
    [InlineData("DECLINED", TransactionStatus.Failed)]
    [InlineData("EXPIRED", TransactionStatus.Expired)]
    public async Task An_unpaid_transaction_ends_and_the_merchant_is_told(string bankStatus, TransactionStatus expected)
    {
        var id = await CreateTransaction();
        BankSays(bankStatus);
        _clock.Advance(TimeSpan.FromMinutes(10));

        await RunChecks();

        Assert.Equal(expected, (await Load(id)).Status);
        Assert.Single(await Webhooks(id));
    }

    [Theory]
    [InlineData("customer has not paid yet")]
    [InlineData("bank is down")]
    [InlineData("wrong PSP key")]
    [InlineData("other amount")]
    [InlineData("incomplete answer")]
    public async Task Without_a_certain_outcome_nothing_changes_even_long_after_the_deadline(string situation)
    {
        var id = await CreateTransaction();
        switch (situation)
        {
            case "customer has not paid yet": BankSays("CREATED"); break;
            case "bank is down": BankAnswers(HttpStatusCode.InternalServerError, ""); break;
            case "wrong PSP key": BankAnswers(HttpStatusCode.Unauthorized, """{"code":"invalid_signature"}"""); break;
            case "other amount": BankSays("APPROVED", amount: "1.00"); break;
            case "incomplete answer": BankAnswers(HttpStatusCode.OK, """{"status":"APPROVED"}"""); break;
        }

        _clock.Advance(TimeSpan.FromHours(2));
        await RunChecks();

        var transaction = await Load(id);
        Assert.Single(AskedForThisMerchant());
        Assert.Equal(TransactionStatus.AwaitingPayment, transaction.Status);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddHours(1), transaction.NextCheckAt); // and it is asked again
        Assert.Empty(await Webhooks(id));
    }

    [Fact]
    public async Task A_payment_unknown_to_the_bank_expires_only_a_minute_after_the_deadline()
    {
        var id = await CreateTransaction();
        BankAnswers(HttpStatusCode.NotFound, """{"code":"unknown_payment"}""");

        _clock.Advance(TimeSpan.FromMinutes(10));
        await RunChecks();
        Assert.Equal(TransactionStatus.AwaitingPayment, (await Load(id)).Status);

        _clock.Advance(TimeSpan.FromMinutes(1));
        await RunChecks();
        Assert.Equal(TransactionStatus.Expired, (await Load(id)).Status);
    }

    [Fact]
    public async Task A_transaction_without_a_chosen_method_expires_at_the_deadline_without_asking_the_bank()
    {
        var id = await CreateTransaction(isMethodChosen: false);

        _clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        await RunChecks();
        Assert.Equal(TransactionStatus.Initiated, (await Load(id)).Status);

        _clock.Advance(TimeSpan.FromSeconds(1));
        await RunChecks();

        var transaction = await Load(id);
        Assert.Equal((TransactionStatus.Expired, null), (transaction.Status, transaction.NextCheckAt));
        Assert.Single(await Webhooks(id));
        Assert.Empty(AskedForThisMerchant());
    }

    [Fact]
    public async Task A_callback_that_arrives_during_the_check_is_not_processed_twice()
    {
        var id = await CreateTransaction();
        _bank.Answers[_bankMerchantId] = async () =>
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IPaymentOutcomeRecorder>().Record(
                new PaymentOutcome(id, true, _globalId, Now.AddSeconds(30).UtcDateTime, 110.00m, "RSD", null), CancellationToken.None);
            return (HttpStatusCode.OK, Answer("APPROVED"));
        };
        _clock.Advance(TimeSpan.FromMinutes(1));

        await RunChecks();

        Assert.Equal(TransactionEventSource.PaymentCallback, Assert.Single((await Load(id)).Events, e => e.ToStatus == TransactionStatus.Success).Source);
        Assert.Single(await Webhooks(id));
    }

    [Fact]
    public async Task Several_psp_instances_never_take_the_same_transaction()
    {
        var ids = new List<Guid>();
        for (var i = 0; i < 20; i++)
        {
            ids.Add(await CreateTransaction());
        }

        _clock.Advance(TimeSpan.FromMinutes(1));
        var taken = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => TakeAllDue()));

        Assert.Equal(ids.Order(), taken.SelectMany(t => t).Where(ids.Contains).Order());
    }

    [Fact]
    public async Task A_returning_customer_does_not_wait_for_the_background_job()
    {
        var id = await CreateTransaction(paymentId: "return-" + _globalId);
        BankSays("APPROVED");
        using var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var page = (await client.GetAsync($"/payments/return?paymentId=return-{_globalId}")).Headers.Location!.OriginalString;
        var next = await client.GetAsync(page);

        Assert.Equal(TransactionStatus.Success, (await Load(id)).Status);
        Assert.StartsWith("https://merchant.test/success", next.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_background_job_makes_the_checks()
    {
        var id = await CreateTransaction();
        BankSays("APPROVED");
        _clock.Advance(TimeSpan.FromMinutes(1));

        await using var factory = CreateFactory(withWorker: true);
        factory.CreateClient();
        for (var i = 0; i < 100 && (await Load(id)).Status != TransactionStatus.Success; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(5));
            await Task.Delay(100);
        }

        Assert.Equal(TransactionStatus.Success, (await Load(id)).Status);
    }

    private WebApplicationFactory<Program> CreateFactory(bool withWorker) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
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
                services.AddHttpClient<BankClient>().ConfigurePrimaryHttpMessageHandler(() => _bank);
                if (!withWorker)
                {
                    services.RemoveStatusWorker();
                }
            });
        });

    /// <summary>What the background job does in one round.</summary>
    private async Task RunChecks()
    {
        foreach (var id in await TakeAllDue())
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<TransactionStatusChecker>().Check(id, CancellationToken.None);
        }
    }

    private async Task<List<Guid>> TakeAllDue()
    {
        var ids = new List<Guid>();
        IReadOnlyList<Guid> taken;
        do
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            taken = await scope.ServiceProvider.GetRequiredService<DueTransactions>().Take(CancellationToken.None);
            ids.AddRange(taken);
        }
        while (taken.Count > 0);
        return ids;
    }

    private void BankSays(string status, string amount = "110.00") => BankAnswers(HttpStatusCode.OK, Answer(status, amount));

    private void BankAnswers(HttpStatusCode status, string body) => _bank.Answers[_bankMerchantId] = () => Task.FromResult((status, body));

    private string Answer(string status, string amount = "110.00") => status is "APPROVED" or "DECLINED"
        ? $$"""{"paymentId":"x","status":"{{status}}","globalTransactionId":"{{_globalId}}","acquirerTimestamp":"2026-12-26T10:00:30.000Z","amount":{{amount}},"currency":"RSD","declineReason":null}"""
        : $$"""{"paymentId":"x","status":"{{status}}","globalTransactionId":null,"acquirerTimestamp":null,"amount":{{amount}},"currency":"RSD","declineReason":null}""";

    private IEnumerable<string> AskedForThisMerchant() => _bank.Requests.Where(m => m == _bankMerchantId);

    private async Task<Transaction> Load(Guid id)
    {
        await using var db = database.CreateContext();
        return await db.Transactions.Include(t => t.Events).SingleAsync(t => t.Id == id);
    }

    private async Task<List<string>> Webhooks(Guid id)
    {
        await using var db = database.CreateContext();
        return await db.WebhookMessages.Where(m => m.TransactionId == id).Select(m => m.Payload).ToListAsync();
    }

    private async Task<Guid> CreateTransaction(bool isMethodChosen = true, string? paymentId = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var transaction = Transaction.Create(_clientId, Guid.NewGuid().ToString("N"), 110.00m, "RSD", Now.UtcDateTime,
            Now.AddMinutes(10).UtcDateTime, RandomNumberGenerator.GetHexString(22), Now.UtcDateTime);
        transaction.SetAmountHmac(scope.ServiceProvider.GetRequiredService<AmountSigner>().Sign(transaction));
        if (isMethodChosen)
        {
            transaction.ChoosePaymentMethod(_cardId, Now.UtcDateTime);
            var requests = scope.ServiceProvider.GetRequiredService<BankRequestStore>();
            var request = await requests.GetOrCreate(transaction.Id, _bankMerchantId, CancellationToken.None);
            if (paymentId is not null)
            {
                await requests.SaveAnswer(request, paymentId, new Uri("https://bank.test/pay"), CancellationToken.None);
            }
        }

        await using var db = database.CreateContext();
        db.Transactions.Add(transaction);
        await db.SaveChangesAsync();
        return transaction.Id;
    }
}
