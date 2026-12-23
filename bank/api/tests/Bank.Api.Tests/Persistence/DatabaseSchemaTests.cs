using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Tests.Persistence;

[Collection(DatabaseCollection.Name)]
public class DatabaseSchemaTests(DatabaseFixture database)
{
    private static readonly DateTime Now = new(2026, 12, 18, 13, 30, 0, 123, DateTimeKind.Utc);

    [Fact]
    public async Task The_same_psp_request_can_open_only_one_payment()
    {
        await using var db = database.CreateContext();
        var merchant = await AddMerchant(db);
        var otherMerchant = await AddMerchant(db);

        // The STAN repeats over time and between merchants, so alone it does not identify a payment.
        db.PaymentRequests.AddRange(
            NewRequest(merchant.Id, "000001", Now),
            NewRequest(merchant.Id, "000001", Now.AddMilliseconds(1)),
            NewRequest(otherMerchant.Id, "000001", Now));
        await db.SaveChangesAsync();

        db.PaymentRequests.Add(NewRequest(merchant.Id, "000001", Now));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.True(exception.IsDuplicateKey("IX_payment_requests_merchant_ref_stan_psp_timestamp"));
    }

    [Fact]
    public async Task An_account_cannot_reserve_more_than_its_balance()
    {
        await using var db = database.CreateContext();
        var account = (await AddMerchant(db)).Account;

        account.Balance = 100m;
        account.Reserved = 100m;
        await db.SaveChangesAsync();

        account.Reserved = 100.01m;
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private static async Task<Merchant> AddMerchant(BankDbContext db)
    {
        var merchant = new Merchant
        {
            Id = Guid.NewGuid(),
            MerchantId = $"TEST-{Guid.NewGuid():N}"[..32],
            Name = "Test merchant",
            Status = MerchantStatus.Active,
            CreatedAt = Now,
            PspClient = new PspClient
            {
                Id = Guid.NewGuid(),
                PspId = $"TEST-{Guid.NewGuid():N}"[..32],
                Name = "Test PSP",
                Status = PspStatus.Active,
                CallbackUrl = "https://psp.test/callback",
                ReturnUrl = "https://psp.test/return",
                CallbackSecretEncrypted = "not-a-real-secret",
                CreatedAt = Now,
            },
            Account = new Account
            {
                Id = Guid.NewGuid(),
                AccountNumber = Random.Shared.NextInt64(1_000_000_000_000_000_00).ToString("D18"),
                Currency = "RSD",
                AccountType = AccountType.Merchant,
                CreatedAt = Now,
            },
        };
        db.Merchants.Add(merchant);
        await db.SaveChangesAsync();
        return merchant;
    }

    private static PaymentRequest NewRequest(Guid merchantRef, string stan, DateTime pspTimestamp) =>
        PaymentRequest.Create(Guid.NewGuid().ToString("N"), merchantRef, stan, pspTimestamp, 110.50m, "RSD", PayMethod.Card, Now.AddMinutes(10), Now);
}
