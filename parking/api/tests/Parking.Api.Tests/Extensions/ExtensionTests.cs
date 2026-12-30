using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Common;
using Parking.Api.Features.Extensions;
using Parking.Api.Features.Payments;
using Parking.Api.Features.Refunds;
using Parking.Api.Features.Sessions;
using Parking.Api.Features.StatusChecks;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Api.Tests.Persistence;
using Parking.Api.Tests.Sessions;
using Parking.Domain;

namespace Parking.Api.Tests.Extensions;

[Collection(DatabaseCollection.Name)]
public class ExtensionTests(DatabaseFixture database)
{
    // Thursday 17 December 2026, 10:00 in Belgrade: the red zone costs 120 RSD per hour.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task The_driver_gets_every_allowed_duration_with_its_price()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);

        var result = await GetOptions(session.UserId, session.Id);

        // As in the seed data: steps of 30 minutes, at most 60.
        Assert.Equal(
            [(30, 60m, "RSD", session.EndsAt!.Value.AddMinutes(30)), (60, 120m, "RSD", session.EndsAt.Value.AddMinutes(60))],
            result.Value.Select(q => (q.Minutes, q.Amount, q.Currency, q.EndsAtUtc)));
    }

    [Fact]
    public async Task Another_drivers_session_and_a_zone_without_extensions_are_refused()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        var hospital = await AddActiveSession(SeedData.HospitalId);

        Assert.Equal("session_not_found", (await GetOptions(hospital.UserId, session.Id)).Error?.Code);
        Assert.Equal("session_not_found", (await Extend(hospital, session.Id)).Error?.Code);
        Assert.Equal("extension_not_allowed", (await GetOptions(hospital.UserId, hospital.Id)).Error?.Code);
        Assert.Equal("extension_not_allowed", (await Extend(hospital)).Error?.Code);
    }

    [Fact]
    public async Task Buying_an_extension_saves_its_order_and_does_not_change_the_session()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);

        var result = await Extend(session);

        var saved = await Load(session.Id);
        var order = Assert.Single(saved.Orders);
        Assert.Equal((OrderType.Extension, OrderStatus.PendingPayment, 120m, 60), (order.OrderType, order.Status, order.Amount, order.DurationMinutes));
        Assert.Equal(order.PaymentUrl, result.Value.PaymentUrl);
        var extension = Assert.Single(saved.Extensions);
        Assert.Equal((ExtensionStatus.Pending, order.Id, 60, session.EndsAt!.Value, null),
            (extension.Status, extension.OrderId, extension.AddedMinutes, extension.EndsAtBefore, extension.EndsAtAfter));
        // Nothing is given before the payment.
        Assert.Equal((SessionStatus.Active, session.EndsAt, 0), (saved.Status, saved.EndsAt, saved.ExtensionsCount));
        Assert.Equal(["EXTENSION>PENDING", "ORDER>PENDING_PAYMENT"],
            saved.StatusHistory.Select(h => $"{UpperSnakeEnumConverter<HistoryEntityType>.ToText(h.EntityType)}>{h.ToStatus}").Order());
        Assert.Equal("extension_in_progress", (await GetOptions(session.UserId, session.Id)).Error?.Code);
    }

    [Fact]
    public async Task Of_many_parallel_extensions_only_one_is_accepted()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Extend(session))));

        Assert.Single(results, r => r.IsSuccess);
        Assert.All(results.Where(r => !r.IsSuccess), r => Assert.Equal("extension_in_progress", r.Error!.Code));
        Assert.Single((await Load(session.Id)).Orders);
    }

    [Fact]
    public async Task A_double_click_gets_the_same_payment_link()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        var key = NewKey();

        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => Extend(session, key: key))));

        Assert.Single(results.Select(r => r.Value.PaymentUrl).Distinct());
        Assert.Single((await Load(session.Id)).Orders);
    }

    [Fact]
    public async Task Wrong_price_wrong_duration_and_a_key_of_another_request_are_refused()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        var other = await AddActiveSession(SeedData.Zone1Id, session.UserId);
        var key = NewKey();
        await Extend(other, key: key);

        Assert.Equal("price_changed", (await Extend(session, command: new ExtendSessionCommand(60, 100m))).Error?.Code);
        Assert.Equal("duration_not_allowed", (await Extend(session, command: new ExtendSessionCommand(90, 180m))).Error?.Code);
        Assert.Equal("idempotency_key_reused", (await Extend(session, key: key)).Error?.Code);
        Assert.Empty((await Load(session.Id)).Orders);
    }

    [Fact]
    public async Task The_second_request_sees_what_changed_while_it_waited_for_the_session()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        await using var db = database.CreateContext();
        await using var transaction = await db.Database.BeginTransactionAsync();
        var locked = await db.ParkingSessions.FromSql($"SELECT * FROM parking_sessions WHERE id = {session.Id} FOR UPDATE").SingleAsync();

        // The last allowed extension is applied while another one is being requested.
        var waiting = Task.Run(() => Extend(session));
        await Task.Delay(300);
        Assert.False(waiting.IsCompleted);
        locked.ExtensionsCount = 2;
        await db.SaveChangesAsync();
        await transaction.CommitAsync();

        Assert.Equal("extension_limit_reached", (await waiting).Error?.Code);
    }

    [Fact]
    public async Task A_payment_confirmed_after_the_parking_ran_out_still_extends_it()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        _clock.Advance(TimeSpan.FromMinutes(25));
        await Extend(session);

        // The time runs out during the payment, and the session waits for the outcome.
        _clock.Advance(TimeSpan.FromMinutes(7));
        var paidAt = _clock.GetUtcNow();
        await CloseExpiredSessions();
        Assert.Equal(SessionStatus.Active, (await Load(session.Id)).Status);
        _clock.Advance(TimeSpan.FromMinutes(2));
        await Confirm(session.Id, "SUCCESS", paidAt);
        await CloseExpiredSessions();

        var saved = await Load(session.Id);
        Assert.Equal((SessionStatus.Active, session.StartsAt, session.EndsAt!.Value.AddMinutes(60), 1),
            (saved.Status, saved.StartsAt, saved.EndsAt, saved.ExtensionsCount));
        Assert.Equal((OrderStatus.Paid, RefundStatus.None), (saved.Orders[0].Status, saved.Orders[0].RefundStatus));
        Assert.Contains("EXTENSION PENDING>APPLIED", History(saved));

        // Extended time runs out like any other.
        _clock.Advance(TimeSpan.FromMinutes(60));
        await CloseExpiredSessions();
        Assert.Equal(SessionStatus.Expired, (await Load(session.Id)).Status);
    }

    [Fact]
    public async Task A_payment_confirmed_after_the_extended_time_is_refunded_and_the_session_keeps_its_end()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        await Extend(session);
        var paidAt = _clock.GetUtcNow();
        _clock.Advance(TimeSpan.FromMinutes(90));

        await Confirm(session.Id, "SUCCESS", paidAt);

        var rejected = await Load(session.Id);
        Assert.Equal((session.EndsAt, 0), (rejected.EndsAt, rejected.ExtensionsCount));
        Assert.Equal((OrderStatus.Paid, RefundStatus.Requested), (rejected.Orders[0].Status, rejected.Orders[0].RefundStatus));
        Assert.Equal(ExtensionStatus.Rejected, rejected.Extensions[0].Status);

        // The session no longer waits, and the refund ends independently of it.
        await CloseExpiredSessions();
        await SendRefund(rejected.Orders[0].Id);

        var refunded = await Load(session.Id);
        Assert.Equal((SessionStatus.Expired, RefundStatus.Completed, ExtensionStatus.Refunded),
            (refunded.Status, refunded.Orders[0].RefundStatus, refunded.Extensions[0].Status));
        Assert.Equal(["EXTENSION PENDING>REJECTED", "EXTENSION REJECTED>REFUNDED"], History(refunded).Where(h => h.StartsWith("EXTENSION P") || h.StartsWith("EXTENSION R")));
    }

    [Fact]
    public async Task An_unpaid_extension_changes_nothing_and_another_one_can_be_bought()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        await Extend(session);

        await Confirm(session.Id, "FAILED", null);

        var saved = await Load(session.Id);
        Assert.Equal((SessionStatus.Active, session.EndsAt, 0), (saved.Status, saved.EndsAt, saved.ExtensionsCount));
        Assert.Equal((OrderStatus.Failed, RefundStatus.None, ExtensionStatus.Rejected),
            (saved.Orders[0].Status, saved.Orders[0].RefundStatus, saved.Extensions[0].Status));
        Assert.True((await Extend(session)).IsSuccess);
    }

    [Fact]
    public async Task The_driver_can_continue_the_payment_until_its_deadline()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);
        var paymentUrl = (await Extend(session)).Value.PaymentUrl;

        Assert.Equal(paymentUrl, await ShownPaymentUrl());
        _clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Null(await ShownPaymentUrl());

        async Task<string?> ShownPaymentUrl()
        {
            await using var db = database.CreateContext();
            return (await new GetSessionsHandler(db, _clock).Handle(session.UserId, CancellationToken.None)).Single().Orders.Single().PaymentUrl;
        }
    }

    /// <summary>The PSP's answer about the session's only order, through the same code that a webhook uses.</summary>
    private async Task Confirm(Guid sessionId, string status, DateTimeOffset? paidAt)
    {
        var order = Assert.Single((await Load(sessionId)).Orders);
        var psp = new FakePspClient
        {
            Transaction = new PspTransaction(order.PspTransactionId, order.MerchantOrderId, status, order.Amount, order.Currency,
                paidAt is null ? null : Guid.NewGuid().ToString(), paidAt),
        };
        await using var db = database.CreateContext();
        var outcome = new PaymentOutcome(db, NullLogger<PaymentOutcome>.Instance);
        await new OrderStatusChecker(db, psp, outcome, _clock, NullLogger<OrderStatusChecker>.Instance).Check(order.Id, CancellationToken.None);
    }

    private async Task SendRefund(Guid orderId)
    {
        await using var db = database.CreateContext();
        await new RefundSender(db, new FakePspClient { Refund = new PspRefund("COMPLETED") },
            new RefundOutcome(db, NullLogger<RefundOutcome>.Instance), _clock, NullLogger<RefundSender>.Instance).Send(orderId, CancellationToken.None);
    }

    private async Task CloseExpiredSessions()
    {
        await using var db = database.CreateContext();
        await new SessionExpiry(db, _clock).CloseBatch(CancellationToken.None);
    }

    private static IEnumerable<string> History(ParkingSession session) => session.StatusHistory
        .OrderBy(h => h.Id)
        .Select(h => $"{UpperSnakeEnumConverter<HistoryEntityType>.ToText(h.EntityType)} {h.FromStatus}>{h.ToStatus}");

    private async Task<Result<List<PriceQuote>>> GetOptions(Guid userId, Guid sessionId)
    {
        await using var db = database.CreateContext();
        return await new GetExtensionOptionsHandler(db, _clock).Handle(userId, sessionId, CancellationToken.None);
    }

    /// <summary>By default 60 minutes for the right price, with a new key.</summary>
    private async Task<Result<PaymentLinkResponse>> Extend(
        ParkingSession driver, Guid? sessionId = null, string? key = null, ExtendSessionCommand? command = null)
    {
        await using var db = database.CreateContext();
        var payments = new PaymentStarter(db, new FakePspClient(), NullLogger<PaymentStarter>.Instance);
        return await new ExtendSessionHandler(db, payments, _clock, NullLogger<ExtendSessionHandler>.Instance).Handle(
            driver.UserId, sessionId ?? driver.Id, key ?? NewKey(), command ?? new ExtendSessionCommand(60, 120m), CancellationToken.None);
    }

    private static string NewKey() => Guid.NewGuid().ToString();

    private async Task<ParkingSession> Load(Guid sessionId)
    {
        await using var db = database.CreateContext();
        return await db.ParkingSessions.Include(s => s.Orders).Include(s => s.Extensions).Include(s => s.StatusHistory)
            .SingleAsync(s => s.Id == sessionId);
    }

    private async Task<ParkingSession> AddActiveSession(Guid zoneId, Guid? existingUserId = null)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        await using var db = database.CreateContext();
        var userId = existingUserId ?? Guid.NewGuid();
        if (existingUserId is null)
        {
            db.Users.Add(new User { Id = userId, Email = $"{userId}@example.com", PasswordHash = "not-used", FullName = "Test User", CreatedAt = now });
        }

        var session = new ParkingSession
        {
            Id = Guid.NewGuid(), UserId = userId, ZoneId = zoneId, Status = SessionStatus.Active,
            StartsAt = now.AddMinutes(-30), EndsAt = now.AddMinutes(30), CreatedAt = now.AddMinutes(-30),
            Vehicle = new Vehicle { Id = Guid.NewGuid(), UserId = userId, Plate = $"BG{Random.Shared.Next(100000, 999999)}" },
        };
        db.ParkingSessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }
}
