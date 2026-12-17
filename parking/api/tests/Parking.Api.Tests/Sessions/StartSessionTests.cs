using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Features.Sessions;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Api.Tests.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.Sessions;

[Collection(DatabaseCollection.Name)]
public class StartSessionTests(DatabaseFixture database)
{
    // Thursday 17 December 2026, 10:00 in Belgrade: the red zone costs 120 RSD per hour.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task Creates_a_pending_session_with_the_server_price_and_a_payment_link()
    {
        var (userId, vehicleId) = await CreateUserWithVehicle();
        await using var db = database.CreateContext();

        var result = await Handler(db).Handle(userId, NewKey(), new StartSessionCommand(SeedData.Zone1Id, vehicleId, 60, 120m), default);

        Assert.True(result.IsSuccess);
        await using var fresh = database.CreateContext();
        var session = await fresh.ParkingSessions.Include(s => s.Orders).Include(s => s.StatusHistory)
            .SingleAsync(s => s.Id == result.Value.SessionId);
        var order = Assert.Single(session.Orders);
        Assert.Equal(SessionStatus.Pending, session.Status);
        Assert.Null(session.StartsAt);
        Assert.Equal((OrderStatus.PendingPayment, 120m, "RSD"), (order.Status, order.Amount, order.Currency));
        Assert.Equal(_clock.GetUtcNow().UtcDateTime.AddMinutes(10), order.ExpiresAt);
        Assert.Equal(DateTimeKind.Utc, order.ExpiresAt.Kind);
        Assert.Equal(order.PaymentUrl, result.Value.PaymentUrl);
        Assert.Equal(2, session.StatusHistory.Count);
    }

    [Fact]
    public async Task A_double_click_creates_only_one_session()
    {
        var (userId, vehicleId) = await CreateUserWithVehicle();
        var command = new StartSessionCommand(SeedData.Zone1Id, vehicleId, 60, 120m);
        var key = NewKey();
        await using var db1 = database.CreateContext();
        await using var db2 = database.CreateContext();

        var results = await Task.WhenAll(
            Task.Run(() => Handler(db1).Handle(userId, key, command, default)),
            Task.Run(() => Handler(db2).Handle(userId, key, command, default)));

        Assert.All(results, r => Assert.True(r.IsSuccess));
        Assert.Equal(results[0].Value.SessionId, results[1].Value.SessionId);
    }

    [Fact]
    public async Task A_vehicle_cannot_have_two_open_sessions()
    {
        var (userId, vehicleId) = await CreateUserWithVehicle();
        var command = new StartSessionCommand(SeedData.Zone1Id, vehicleId, 60, 120m);
        await using var db = database.CreateContext();
        await Handler(db).Handle(userId, NewKey(), command, default);

        await using var db2 = database.CreateContext();
        var second = await Handler(db2).Handle(userId, NewKey(), command, default);

        Assert.Equal("vehicle_has_open_session", second.Error?.Code);
    }

    [Fact]
    public async Task Wrong_price_and_another_users_vehicle_are_rejected()
    {
        var (userId, vehicleId) = await CreateUserWithVehicle();
        var (otherUserId, _) = await CreateUserWithVehicle();
        await using var db = database.CreateContext();

        var oldPrice = await Handler(db).Handle(userId, NewKey(), new StartSessionCommand(SeedData.Zone1Id, vehicleId, 60, 100m), default);
        var notMine = await Handler(db).Handle(otherUserId, NewKey(), new StartSessionCommand(SeedData.Zone1Id, vehicleId, 60, 120m), default);

        Assert.Equal("price_changed", oldPrice.Error?.Code);
        Assert.Equal("vehicle_not_found", notMine.Error?.Code);
        Assert.False(await db.ParkingSessions.AnyAsync(s => s.VehicleId == vehicleId));
    }

    [Fact]
    public async Task When_the_psp_is_down_the_same_request_can_be_repeated()
    {
        var (userId, vehicleId) = await CreateUserWithVehicle();
        var command = new StartSessionCommand(SeedData.Zone1Id, vehicleId, 60, 120m);
        var key = NewKey();
        var psp = new UnreliablePsp { IsDown = true };
        await using var db = database.CreateContext();

        var whileDown = await Handler(db, psp).Handle(userId, key, command, default);
        psp.IsDown = false;
        await using var db2 = database.CreateContext();
        var retry = await Handler(db2, psp).Handle(userId, key, command, default);

        Assert.Equal("payment_unavailable", whileDown.Error?.Code);
        Assert.True(retry.IsSuccess);
        Assert.Equal(1, await db2.ParkingOrders.CountAsync(o => o.IdempotencyKey == key));
    }

    [Fact]
    public async Task Drivers_see_only_their_own_sessions_with_orders()
    {
        var (userId, vehicleId) = await CreateUserWithVehicle();
        var (otherUserId, otherVehicleId) = await CreateUserWithVehicle();
        await using var db = database.CreateContext();
        await Handler(db).Handle(userId, NewKey(), new StartSessionCommand(SeedData.Zone1Id, vehicleId, 60, 120m), default);
        await Handler(db).Handle(otherUserId, NewKey(), new StartSessionCommand(SeedData.Zone1Id, otherVehicleId, 60, 120m), default);

        var sessions = await new GetSessionsHandler(db, _clock).Handle(userId, default);

        var session = Assert.Single(sessions);
        Assert.Equal(("Z1", SessionStatus.Pending), (session.ZoneCode, session.Status));
        var order = Assert.Single(session.Orders);
        Assert.Equal((OrderType.New, 120m, OrderStatus.PendingPayment), (order.Type, order.Amount, order.Status));
    }

    private StartSessionHandler Handler(ParkingDbContext db, IPspClient? psp = null) =>
        new(db, psp ?? new FakePspClient(), _clock, NullLogger<StartSessionHandler>.Instance);

    private static string NewKey() => Guid.NewGuid().ToString();

    private async Task<(Guid UserId, Guid VehicleId)> CreateUserWithVehicle()
    {
        await using var db = database.CreateContext();
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = $"{Guid.NewGuid()}@example.com",
            PasswordHash = "not-used",
            FullName = "Test User",
            CreatedAt = DateTime.UtcNow,
        };
        var vehicle = new Vehicle { Id = Guid.NewGuid(), User = user, Plate = $"BG{Random.Shared.Next(100000, 999999)}" };
        db.Vehicles.Add(vehicle);
        await db.SaveChangesAsync();
        return (user.Id, vehicle.Id);
    }

    private sealed class UnreliablePsp : IPspClient
    {
        public bool IsDown { get; set; }

        public Task<PspPayment> InitiatePayment(PaymentRequest request, CancellationToken ct) =>
            IsDown ? throw new HttpRequestException("PSP is down") : new FakePspClient().InitiatePayment(request, ct);
    }
}
