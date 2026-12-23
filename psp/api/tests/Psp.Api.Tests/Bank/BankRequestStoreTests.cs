using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;
using Psp.Api.Tests.Persistence;
using Psp.BankIntegration;

namespace Psp.Api.Tests.Bank;

[Collection(DatabaseCollection.Name)]
public sealed class BankRequestStoreTests(DatabaseFixture database)
{
    // More precise than a millisecond on purpose: the contract, and so the key, has only milliseconds.
    private static readonly DateTimeOffset Now = new DateTimeOffset(2026, 12, 22, 10, 0, 0, 123, TimeSpan.Zero).AddTicks(4567);

    [Fact]
    public async Task Parallel_requests_of_one_transaction_get_the_same_stan_and_timestamp()
    {
        var transactionId = Guid.NewGuid();

        var requests = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => GetOrCreate(transactionId)));

        Assert.Single(requests.Select(r => (r.Stan, r.PspTimestamp)).Distinct());

        await using var db = database.CreateBankContext();
        var saved = await db.BankRequests.SingleAsync(r => r.TransactionId == transactionId);
        Assert.Equal(requests[0].Stan, saved.Stan);
        Assert.Equal(new DateTime(2026, 12, 22, 10, 0, 0, 123, DateTimeKind.Utc), saved.PspTimestamp);
    }

    [Fact]
    public async Task Parallel_transactions_never_share_a_stan()
    {
        var requests = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => GetOrCreate(Guid.NewGuid())));

        Assert.Equal(20, requests.Select(r => r.Stan).Distinct().Count());
        Assert.All(requests, r => Assert.Matches("^[0-9]{6}$", r.Stan));
    }

    [Theory]
    [InlineData(1, "000001")]
    [InlineData(999_999, "999999")]
    [InlineData(1_000_000, "000001")]
    public void The_stan_starts_again_after_six_nines(long number, string expected) =>
        Assert.Equal(expected, BankRequestStore.ToStan(number));

    // Every call has its own context, as every HTTP request does.
    private async Task<BankRequest> GetOrCreate(Guid transactionId)
    {
        await using var db = database.CreateBankContext();
        return await new BankRequestStore(db, new FakeTimeProvider(Now)).GetOrCreate(transactionId, "BANK-MERCH-TEST", CancellationToken.None);
    }
}
