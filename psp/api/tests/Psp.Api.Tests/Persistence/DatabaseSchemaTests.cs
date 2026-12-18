using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;

namespace Psp.Api.Tests.Persistence;

[Collection(DatabaseCollection.Name)]
public class DatabaseSchemaTests(DatabaseFixture database)
{
    private static readonly DateTime Now = new(2026, 12, 18, 13, 30, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Migrations_insert_the_payment_methods()
    {
        await using var db = database.CreateContext();

        var codes = await db.PaymentMethods.Where(m => m.Enabled).Select(m => m.Code).OrderBy(c => c).ToListAsync();

        Assert.Equal(["CARD", "QR_IPS"], codes);
    }

    [Fact]
    public async Task A_merchant_order_can_have_only_one_transaction()
    {
        await using var db = database.CreateContext();
        var client = await AddClient(db);
        var otherClient = await AddClient(db);

        // Another merchant may use the same order ID.
        db.Transactions.AddRange(NewTransaction(client.Id, "order-1"), NewTransaction(otherClient.Id, "order-1"));
        await db.SaveChangesAsync();

        db.Transactions.Add(NewTransaction(client.Id, "order-1"));

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.True(exception.IsDuplicateKey("IX_transactions_client_id_merchant_order_id"));
    }

    [Fact]
    public async Task A_transaction_is_stored_with_its_whole_history()
    {
        Guid id;
        await using (var db = database.CreateContext())
        {
            var transaction = NewTransaction((await AddClient(db)).Id, "order-history");
            db.Transactions.Add(transaction);
            await db.SaveChangesAsync();

            transaction.ChoosePaymentMethod(SeedData.CardMethodId, Now.AddMinutes(1));
            transaction.MarkSucceeded("gtid-history", Now.AddMinutes(2), TransactionEventSource.PaymentCallback, Now.AddMinutes(2));
            await db.SaveChangesAsync();
            id = transaction.Id;
        }

        await using var reader = database.CreateContext();
        var stored = await reader.Transactions.Include(t => t.Events).SingleAsync(t => t.Id == id);

        Assert.Equal(TransactionStatus.Success, stored.Status);
        Assert.Equal(110.50m, stored.Amount);
        Assert.Equal(DateTimeKind.Utc, stored.AcquirerTimestamp!.Value.Kind);
        Assert.Equal(1, stored.Version);
        Assert.Equal(
            [TransactionStatus.Initiated, TransactionStatus.AwaitingPayment, TransactionStatus.Success],
            stored.Events.OrderBy(e => e.Id).Select(e => e.ToStatus));

        // Statuses are stored as text, readable in the database.
        var statusText = await reader.Database
            .SqlQuery<string>($"SELECT status AS Value FROM transactions WHERE id = {id}")
            .SingleAsync();
        Assert.Equal("SUCCESS", statusText);
    }

    [Fact]
    public async Task Two_simultaneous_changes_of_a_transaction_cannot_both_be_saved()
    {
        Guid id;
        await using (var db = database.CreateContext())
        {
            var transaction = NewTransaction((await AddClient(db)).Id, "order-race");
            transaction.ChoosePaymentMethod(SeedData.CardMethodId, Now);
            db.Transactions.Add(transaction);
            await db.SaveChangesAsync();
            id = transaction.Id;
        }

        // The bank's callback and the status check read the same transaction at the same moment.
        await using var callback = database.CreateContext();
        await using var statusCheck = database.CreateContext();
        var seenByCallback = await callback.Transactions.SingleAsync(t => t.Id == id);
        var seenByStatusCheck = await statusCheck.Transactions.SingleAsync(t => t.Id == id);

        seenByCallback.MarkSucceeded("gtid-race", Now, TransactionEventSource.PaymentCallback, Now);
        seenByStatusCheck.MarkFailed("gtid-race", Now, "insufficient_funds", TransactionEventSource.StatusCheck, Now);

        await callback.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => statusCheck.SaveChangesAsync());

        await using var reader = database.CreateContext();
        var stored = await reader.Transactions.Include(t => t.Events).SingleAsync(t => t.Id == id);
        Assert.Equal(TransactionStatus.Success, stored.Status);
        Assert.DoesNotContain(stored.Events, e => e.ToStatus == TransactionStatus.Failed);
    }

    private static async Task<Client> AddClient(PspDbContext db)
    {
        var client = new Client
        {
            Id = Guid.NewGuid(),
            MerchantId = $"TEST-{Guid.NewGuid():N}"[..32],
            Name = "Test merchant",
            Status = ClientStatus.Active,
            SuccessUrl = "https://merchant.test/success",
            FailedUrl = "https://merchant.test/failed",
            ErrorUrl = "https://merchant.test/error",
            WebhookUrl = "https://merchant.test/webhook",
            WebhookSecretEncrypted = "not-a-real-secret",
            CreatedAt = Now,
        };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return client;
    }

    private static Transaction NewTransaction(Guid clientId, string merchantOrderId) =>
        Transaction.Create(clientId, merchantOrderId, 110.50m, "RSD", Now, Now.AddMinutes(10), Guid.NewGuid().ToString("N"), Now);
}
