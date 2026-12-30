using System.Security.Cryptography;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.Callbacks;
using Bank.Api.Features.Cards;
using Bank.Api.Features.Payments;
using Bank.Api.Features.Registration;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Payments;

[Collection(DatabaseCollection.Name)]
public sealed class PayByCardTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly CardSecurity _cardSecurity = TestKeys.CardSecurity();
    private Guid _merchantRef;
    private int _stan;

    public async Task InitializeAsync()
    {
        var protector = TestKeys.Protector();
        var (pspId, merchantId) = (NewId(), NewId());
        await using var db = database.CreateContext();
        await new RegisterPspHandler(db, protector, _clock).Handle(
            new RegisterPspCommand(pspId, "Test PSP", "https://psp.test/callback", "https://psp.test/return"), CancellationToken.None);
        await new RegisterMerchantHandler(db, _clock).Handle(
            new RegisterMerchantCommand(merchantId, "Test merchant", pspId, "RSD"), CancellationToken.None);
        _merchantRef = await db.Merchants.Where(m => m.MerchantId == merchantId).Select(m => m.Id).SingleAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task An_approved_payment_reserves_exactly_its_amount()
    {
        var card = await IssueCard(balance: 110m);
        var paymentId = await OpenPayment(110m);

        await Pay(paymentId, card);

        var (payment, outcome) = await Load(paymentId);
        Assert.Equal(PaymentRequestStatus.Completed, payment.Status);
        Assert.Equal((BankTransactionStatus.Approved, null, 110m, "RSD"), (outcome!.Status, outcome.DeclineReason, outcome.Amount, outcome.Currency));
        Assert.Equal(Now.UtcDateTime, outcome.AcquirerTimestamp);
        await AssertFunds(card, balance: 110m, reserved: 110m);
    }

    [Theory]
    [InlineData("unknown card", DeclineReason.InvalidCardData)]
    [InlineData("wrong cvv", DeclineReason.InvalidCardData)]
    [InlineData("wrong expiry date", DeclineReason.InvalidCardData)]
    [InlineData("blocked card", DeclineReason.CardBlocked)]
    [InlineData("not enough money", DeclineReason.InsufficientFunds)]
    [InlineData("other currency", DeclineReason.CurrencyNotSupported)]
    public async Task A_declined_payment_reserves_nothing_and_cannot_be_tried_again(string situation, DeclineReason expected)
    {
        var card = await IssueCard(balance: situation == "not enough money" ? 109.99m : 1_000m, currency: situation == "other currency" ? "EUR" : "RSD");
        var paymentId = await OpenPayment(110m);
        var entered = situation switch
        {
            "unknown card" => card with { Pan = CardNumber.Create(CardBrand.Visa, RandomNumberGenerator.GetString("0123456789", 9)) },
            "wrong cvv" => card with { Cvv = card.Cvv == "123" ? "124" : "123" },
            // With the CVV that belongs to the wrong date, so only the stored date can refuse it.
            "wrong expiry date" => card with { Expiry = new CardExpiry(11, 2029), Cvv = _cardSecurity.ComputeCvv(card.Pan, new CardExpiry(11, 2029)) },
            _ => card,
        };
        if (situation == "blocked card")
        {
            await using var db = database.CreateContext();
            var hash = _cardSecurity.HashPan(card.Pan);
            await db.Cards.Where(c => c.PanHash == hash).ExecuteUpdateAsync(set => set.SetProperty(c => c.Status, CardStatus.Blocked));
        }

        await Pay(paymentId, entered);
        await Pay(paymentId, await IssueCard(balance: 1_000m)); // a good card comes too late

        var (payment, outcome) = await Load(paymentId);
        Assert.Equal(PaymentRequestStatus.Failed, payment.Status);
        Assert.Equal((BankTransactionStatus.Declined, expected), (outcome!.Status, outcome.DeclineReason));
        await AssertFunds(card, reserved: 0m);
    }

    [Fact]
    public async Task Simultaneous_attempts_for_the_same_payment_charge_it_once()
    {
        var card = await IssueCard(balance: 1_000m);
        var paymentId = await OpenPayment(110m);

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Pay(paymentId, card)));

        Assert.Equal(PaymentRequestStatus.Completed, (await Load(paymentId)).Payment.Status);
        await AssertFunds(card, reserved: 110m);
    }

    [Fact]
    public async Task Simultaneous_payments_from_one_account_never_spend_the_same_money_twice()
    {
        var card = await IssueCard(balance: 1_000m); // enough for 9 payments of 110
        var paymentIds = new List<string>();
        for (var i = 0; i < 20; i++)
        {
            paymentIds.Add(await OpenPayment(110m));
        }

        await Task.WhenAll(paymentIds.Select(id => Pay(id, card)));

        var outcomes = new List<BankTransaction>();
        foreach (var id in paymentIds)
        {
            outcomes.Add((await Load(id)).Outcome!);
        }

        Assert.Equal(9, outcomes.Count(o => o.Status == BankTransactionStatus.Approved));
        Assert.Equal(11, outcomes.Count(o => o.DeclineReason == DeclineReason.InsufficientFunds));
        await AssertFunds(card, reserved: 990m);
    }

    [Fact]
    public async Task Nothing_is_charged_after_the_deadline()
    {
        var card = await IssueCard(balance: 1_000m);
        var paymentId = await OpenPayment(110m);
        _clock.Advance(TimeSpan.FromMinutes(10));

        await Pay(paymentId, card);

        Assert.Null((await Load(paymentId)).Outcome);
        await AssertFunds(card, reserved: 0m);
    }

    /// <summary>Every attempt has its own database connection, as every request in the application.</summary>
    private async Task Pay(string paymentId, CardDetails card)
    {
        await using var db = database.CreateContext();
        await new PayByCardHandler(db, _cardSecurity, new PaymentCompletion(db), new CallbackQueue(), _clock, NullLogger<PayByCardHandler>.Instance).Handle(paymentId, card, CancellationToken.None);
    }

    private async Task<CardDetails> IssueCard(decimal balance, string currency = "RSD")
    {
        await using var db = database.CreateContext();
        var account = (await new OpenAccountHandler(db, _clock).Handle(new OpenAccountCommand(currency, balance), CancellationToken.None)).Value;
        var card = (await new IssueCardHandler(db, TestKeys.Protector(), _cardSecurity, _clock).Handle(
            new IssueCardCommand(account.AccountNumber, "Ana Anic", "VISA", "12/29"), CancellationToken.None)).Value;
        return new CardDetails(card.Pan, card.HolderName, new CardExpiry(12, 2029), card.Cvv);
    }

    private async Task<string> OpenPayment(decimal amount)
    {
        await using var db = database.CreateContext();
        var payment = PaymentRequest.Create(RandomNumberGenerator.GetHexString(22), _merchantRef, (++_stan).ToString("D6"), Now.UtcDateTime,
            amount, "RSD", PayMethod.Card, Now.AddMinutes(10).UtcDateTime, Now.UtcDateTime);
        db.PaymentRequests.Add(payment);
        await db.SaveChangesAsync();
        return payment.PaymentId;
    }

    private async Task<(PaymentRequest Payment, BankTransaction? Outcome)> Load(string paymentId)
    {
        await using var db = database.CreateContext();
        var payment = await db.PaymentRequests.SingleAsync(p => p.PaymentId == paymentId);
        return (payment, await db.BankTransactions.SingleOrDefaultAsync(t => t.PaymentRequestId == payment.Id));
    }

    /// <summary>The balance itself does not change, and the reserved part is always the sum of the holds.</summary>
    private async Task AssertFunds(CardDetails card, decimal reserved, decimal? balance = null)
    {
        await using var db = database.CreateContext();
        var hash = _cardSecurity.HashPan(card.Pan);
        var account = await db.Cards.Where(c => c.PanHash == hash).Select(c => c.Account).SingleAsync();
        Assert.Equal(reserved, account.Reserved);
        Assert.Equal(balance ?? account.Balance, account.Balance);
        Assert.Equal(reserved, await db.Holds.Where(h => h.AccountId == account.Id && h.Status == HoldStatus.Active).SumAsync(h => h.Amount));
    }

    private static string NewId() => $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
}
