using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Features.Payments;
using Parking.Api.Features.StatusChecks;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Api.Tests.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.StatusChecks;

/// <summary>No webhook came, so the parking system asks the PSP how the payment ended.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class StatusCheckTests(DatabaseFixture database) : IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PaidAt = Now.AddMinutes(-1);
    private static readonly DateTimeOffset Deadline = Now.AddMinutes(8);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly Guid _id = Guid.NewGuid();
    private readonly string _merchantOrderId = Guid.NewGuid().ToString("N");
    private readonly string _transactionId = Guid.NewGuid().ToString();
    private readonly string _globalId = Guid.NewGuid().ToString();

    public Task InitializeAsync() => CreatePendingOrder();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_paid_order_without_a_webhook_starts_the_parking_from_the_moment_of_payment()
    {
        await Check(() => Transaction("SUCCESS"));

        var order = await LoadOrder();
        Assert.Equal((OrderStatus.Paid, _globalId, (DateTime?)null), (order.Status, order.GlobalTransactionId, order.NextCheckAt));
        Assert.Equal((SessionStatus.Active, PaidAt.UtcDateTime), (order.Session.Status, order.Session.StartsAt));
        Assert.Equal(2, order.Session.StatusHistory.Count);
        Assert.All(order.Session.StatusHistory, h => Assert.Equal(StatusChangeSource.StatusCheck, h.Source));
    }

    [Theory]
    [InlineData("FAILED", OrderStatus.Failed)]
    [InlineData("EXPIRED", OrderStatus.Expired)]
    public async Task An_unpaid_order_frees_the_vehicle(string pspStatus, OrderStatus expected)
    {
        await Check(() => Transaction(pspStatus));

        await AssertEnded(expected);
    }

    [Theory]
    [InlineData("in progress")]
    [InlineData("psp down")]
    [InlineData("another amount")]
    public async Task Without_a_certain_answer_the_order_keeps_waiting(string answer)
    {
        // Long after the deadline: even then an order is not ended only because the PSP does not answer.
        _clock.SetUtcNow(Deadline.AddHours(2));

        await Check(() => answer switch
        {
            "in progress" => Transaction("AWAITING_PAYMENT"),
            "another amount" => Transaction("SUCCESS") with { Amount = 1m },
            _ => throw new HttpRequestException("PSP is down"),
        });

        await AssertStillWaiting();
    }

    [Fact]
    public async Task An_order_unknown_to_the_psp_ends_only_when_it_can_no_longer_be_paid()
    {
        _clock.SetUtcNow(Deadline.AddSeconds(59));
        await Check(() => null);
        await AssertStillWaiting();

        _clock.SetUtcNow(Deadline.AddSeconds(60));
        await Check(() => null);
        await AssertEnded(OrderStatus.Expired);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_webhook_that_comes_during_the_check_is_not_changed_by_it(bool isKnownToPsp)
    {
        _clock.SetUtcNow(Deadline.AddMinutes(2));

        await Check(() =>
        {
            // The PSP is being asked, no row is locked, and the webhook is processed first.
            using var db = database.CreateContext();
            var order = db.ParkingOrders.Include(o => o.Session).Single(o => o.Id == _id);
            Outcome(db).Apply(order, Transaction("SUCCESS"), StatusChangeSource.PspWebhook, _clock.GetUtcNow().UtcDateTime);
            db.SaveChanges();
            return isKnownToPsp ? Transaction("SUCCESS") : null;
        });

        var saved = await LoadOrder();
        Assert.Equal((OrderStatus.Paid, SessionStatus.Active), (saved.Status, saved.Session.Status));
        Assert.Equal(2, saved.Session.StatusHistory.Count);
    }

    [Fact]
    public async Task An_order_is_taken_only_when_due_and_only_once()
    {
        Assert.DoesNotContain(_id, await TakeAll());

        _clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Single(await TakeAll(), id => id == _id);
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddMinutes(1), (await LoadOrder()).NextCheckAt);
    }

    private async Task Check(Func<PspTransaction?> answer)
    {
        await using var db = database.CreateContext();
        await new OrderStatusChecker(db, new AnsweringPsp(answer), Outcome(db), _clock, NullLogger<OrderStatusChecker>.Instance)
            .Check(_id, CancellationToken.None);
    }

    /// <summary>Like the worker: takes until nothing is due. Other tests may have left orders in the shared database.</summary>
    private async Task<List<Guid>> TakeAll()
    {
        var taken = new List<Guid>();
        while (true)
        {
            await using var db = database.CreateContext();
            var batch = await new DueOrders(db, _clock).Take(CancellationToken.None);
            if (batch.Count == 0)
            {
                return taken;
            }

            taken.AddRange(batch);
        }
    }

    private async Task AssertEnded(OrderStatus expected)
    {
        var order = await LoadOrder();
        Assert.Equal((expected, SessionStatus.Cancelled), (order.Status, order.Session.Status));
        Assert.Null(order.NextCheckAt);
        Assert.Null(order.Session.OpenVehicleKey);
    }

    private async Task AssertStillWaiting()
    {
        var order = await LoadOrder();
        Assert.Equal((OrderStatus.PendingPayment, SessionStatus.Pending), (order.Status, order.Session.Status));
        Assert.NotNull(order.NextCheckAt);
        Assert.Empty(order.Session.StatusHistory);
    }

    private PspTransaction Transaction(string status) => new(
        _transactionId, _merchantOrderId, status, 120m, "RSD",
        status is "SUCCESS" or "FAILED" ? _globalId : null, status is "SUCCESS" or "FAILED" ? PaidAt : null);

    private static PaymentOutcome Outcome(ParkingDbContext db) => new(db, NullLogger<PaymentOutcome>.Instance);

    private async Task<ParkingOrder> LoadOrder()
    {
        await using var db = database.CreateContext();
        return await db.ParkingOrders.Include(o => o.Session).ThenInclude(s => s.StatusHistory).SingleAsync(o => o.Id == _id);
    }

    private async Task CreatePendingOrder()
    {
        var created = Now.AddMinutes(-2).UtcDateTime;
        var userId = Guid.NewGuid();
        var user = new User { Id = userId, Email = $"{userId}@example.com", PasswordHash = "not-used", FullName = "Test User", CreatedAt = created };
        await using var db = database.CreateContext();
        db.ParkingOrders.Add(new ParkingOrder
        {
            Id = _id, MerchantOrderId = _merchantOrderId, OrderType = OrderType.New, Amount = 120m, Currency = "RSD",
            DurationMinutes = 60, Status = OrderStatus.PendingPayment, IdempotencyKey = Guid.NewGuid().ToString(),
            PspTransactionId = _transactionId, ExpiresAt = Deadline.UtcDateTime, CreatedAt = created,
            NextCheckAt = Now.AddMinutes(1).UtcDateTime,
            Session = new ParkingSession
            {
                Id = Guid.NewGuid(), User = user, ZoneId = SeedData.Zone1Id, Status = SessionStatus.Pending, CreatedAt = created,
                Vehicle = new Vehicle { Id = Guid.NewGuid(), User = user, Plate = $"BG{Random.Shared.Next(100000, 999999)}" },
            },
        });
        await db.SaveChangesAsync();
    }

    private sealed class AnsweringPsp(Func<PspTransaction?> answer) : IPspClient
    {
        public Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct) => throw new NotSupportedException();

        public Task<PspTransaction?> GetTransaction(string merchantOrderId, CancellationToken ct) => Task.FromResult(answer());

        public Task<PspRefund> RequestRefund(RefundRequest request, CancellationToken ct) => throw new NotSupportedException();
    }
}
