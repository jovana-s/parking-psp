using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Features.Refunds;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Api.Tests.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.Refunds;

/// <summary>The driver paid and did not get the parking, so the parking system asks the PSP to give the money back.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RefundTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly RefundingPsp _psp = new();
    private readonly Guid _id = Guid.NewGuid();
    private readonly string _merchantOrderId = Guid.NewGuid().ToString("N");
    private readonly string _key = Guid.NewGuid().ToString("N");

    public Task InitializeAsync() => CreateOrderWithRequestedRefund();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_refund_is_sent_at_once_and_asked_about_every_minute_until_it_ends()
    {
        _psp.Answers.Enqueue(() => new PspRefund("PENDING"));
        _psp.Answers.Enqueue(() => throw new HttpRequestException("PSP is down"));
        _psp.Answers.Enqueue(() => new PspRefund("COMPLETED"));

        await RunRound();
        await RunRound(); // not due yet
        Assert.Single(_psp.Requests);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(i < 2 ? RefundStatus.Requested : RefundStatus.Completed, (await LoadOrder()).RefundStatus);
            _clock.Advance(TimeSpan.FromMinutes(1));
            await RunRound();
        }

        var order = await LoadOrder();
        // The order stays paid: the history shows that the driver paid and that the money was returned.
        Assert.Equal((OrderStatus.Paid, RefundStatus.Completed, null), (order.Status, order.RefundStatus, order.NextCheckAt));
        Assert.Equal("REQUESTED>COMPLETED", Assert.Single(order.Session.StatusHistory.Select(h => $"{h.FromStatus}>{h.ToStatus}")));
        // Always the same request, so the PSP can never return the money twice.
        Assert.Equal(3, _psp.Requests.Count);
        Assert.Equal(new RefundRequest(_merchantOrderId, 120m, "RSD", _key), Assert.Single(_psp.Requests.Distinct()));
    }

    [Fact]
    public async Task A_refused_refund_is_saved_with_the_reason()
    {
        _psp.Answers.Enqueue(() => new PspRefund("FAILED", "The bank refused the refund: not_refundable."));

        await RunRound();

        var order = await LoadOrder();
        Assert.Equal((OrderStatus.Paid, RefundStatus.Failed, null), (order.Status, order.RefundStatus, order.NextCheckAt));
        Assert.Equal("The bank refused the refund: not_refundable.", Assert.Single(order.Session.StatusHistory).Details);
    }

    [Fact]
    public async Task A_webhook_that_comes_during_the_request_is_not_applied_twice()
    {
        _psp.Answers.Enqueue(() =>
        {
            // The PSP is being asked, no row is locked, and the webhook is processed first.
            using var db = database.CreateContext();
            var order = db.ParkingOrders.Single(o => o.Id == _id);
            Outcome(db).Apply(order, true, null, StatusChangeSource.PspWebhook, Now.UtcDateTime);
            db.SaveChanges();
            return new PspRefund("COMPLETED");
        });

        await RunRound();

        var saved = await LoadOrder();
        Assert.Equal(RefundStatus.Completed, saved.RefundStatus);
        Assert.Equal(StatusChangeSource.PspWebhook, Assert.Single(saved.Session.StatusHistory).Source);
    }

    /// <summary>What the background job does in one round, for this test's order.</summary>
    private async Task RunRound()
    {
        IReadOnlyList<Guid> taken;
        do
        {
            await using var dueDb = database.CreateContext();
            taken = await new DueRefunds(dueDb, _clock).Take(CancellationToken.None);
            if (taken.Contains(_id))
            {
                await using var db = database.CreateContext();
                await new RefundSender(db, _psp, Outcome(db), _clock, NullLogger<RefundSender>.Instance).Send(_id, CancellationToken.None);
            }
        }
        while (taken.Count > 0);
    }

    private static RefundOutcome Outcome(ParkingDbContext db) => new(db, NullLogger<RefundOutcome>.Instance);

    private async Task<ParkingOrder> LoadOrder()
    {
        await using var db = database.CreateContext();
        return await db.ParkingOrders.Include(o => o.Session).ThenInclude(s => s.StatusHistory).SingleAsync(o => o.Id == _id);
    }

    private async Task CreateOrderWithRequestedRefund()
    {
        var created = Now.AddHours(-2).UtcDateTime;
        var userId = Guid.NewGuid();
        var user = new User { Id = userId, Email = $"{userId}@example.com", PasswordHash = "not-used", FullName = "Test User", CreatedAt = created };
        var order = new ParkingOrder
        {
            Id = _id, MerchantOrderId = _merchantOrderId, OrderType = OrderType.New, Amount = 120m, Currency = "RSD",
            DurationMinutes = 60, Status = OrderStatus.PendingPayment, IdempotencyKey = Guid.NewGuid().ToString(),
            PspTransactionId = Guid.NewGuid().ToString(), ExpiresAt = created.AddMinutes(10), CreatedAt = created,
            Session = new ParkingSession
            {
                Id = Guid.NewGuid(), User = user, ZoneId = SeedData.Zone1Id, Status = SessionStatus.Cancelled, CreatedAt = created,
                Vehicle = new Vehicle { Id = Guid.NewGuid(), User = user, Plate = $"BG{Random.Shared.Next(100000, 999999)}" },
            },
        };
        order.MarkPaid(Guid.NewGuid().ToString(), created);
        order.RequestRefund(_key, Now.UtcDateTime);
        await using var db = database.CreateContext();
        db.ParkingOrders.Add(order);
        await db.SaveChangesAsync();
    }

    private sealed class RefundingPsp : IPspClient
    {
        public Queue<Func<PspRefund>> Answers { get; } = new();

        public List<RefundRequest> Requests { get; } = [];

        public Task<PspRefund> RequestRefund(RefundRequest request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(Answers.Dequeue()());
        }

        public Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct) => throw new NotSupportedException();

        public Task<PspTransaction?> GetTransaction(string merchantOrderId, CancellationToken ct) => throw new NotSupportedException();
    }
}
