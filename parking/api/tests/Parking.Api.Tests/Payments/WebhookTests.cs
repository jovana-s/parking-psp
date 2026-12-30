using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Features.Payments;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Psp;
using Parking.Api.Tests.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.Payments;

/// <summary>The PSP tells how a payment ended. Runs the whole application with real, signed requests.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class WebhookTests(DatabaseFixture database) : IAsyncLifetime
{
    private const string Path = "/psp/webhooks";
    private const string RequestSecret = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";
    private const string WebhookSecret = "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8=";
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset PaidAt = Now.AddSeconds(-20);

    private readonly FakeTimeProvider _clock = new(Now);
    private readonly string _orderId = Guid.NewGuid().ToString("N");
    private readonly string _transactionId = Guid.NewGuid().ToString();
    private readonly string _globalId = Guid.NewGuid().ToString();
    private readonly Guid _userId = Guid.NewGuid();
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            host.UseSetting("Jwt:Secret", "test-secret-0123456789-0123456789-abc");
            host.UseSetting("Psp:KeyId", "test-key");
            host.UseSetting("Psp:Secret", RequestSecret);
            host.UseSetting("Psp:WebhookSecret", WebhookSecret);
            host.ConfigureTestServices(services => services.AddSingleton<TimeProvider>(_clock).RemoveWorkers());
        });
        _client = _factory.CreateClient();
        await CreatePendingOrder();
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task A_successful_payment_starts_the_parking_and_a_repeated_message_changes_nothing()
    {
        var eventId = Guid.NewGuid();
        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Send(Body("SUCCESS", eventId))));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var order = await LoadOrder();
        Assert.Equal((OrderStatus.Paid, _globalId, PaidAt.UtcDateTime), (order.Status, order.GlobalTransactionId, order.PaidAt));
        // The time runs from the bank's moment of payment.
        Assert.Equal((SessionStatus.Active, PaidAt.UtcDateTime, PaidAt.AddMinutes(60).UtcDateTime),
            (order.Session.Status, order.Session.StartsAt, order.Session.EndsAt));
        Assert.Equal(["ORDER PENDING_PAYMENT>PAID", "SESSION PENDING>ACTIVE"], History(order));
    }

    [Theory]
    [InlineData("FAILED", OrderStatus.Failed)]
    [InlineData("ERROR", OrderStatus.Failed)]
    [InlineData("EXPIRED", OrderStatus.Expired)]
    public async Task An_unsuccessful_payment_never_starts_the_parking_and_frees_the_vehicle(string pspStatus, OrderStatus expected)
    {
        Assert.Equal(HttpStatusCode.OK, (await Send(Body(pspStatus))).StatusCode);

        var order = await LoadOrder();
        Assert.Equal((expected, SessionStatus.Cancelled), (order.Status, order.Session.Status));
        Assert.Null(order.Session.StartsAt);
        Assert.Null(order.Session.OpenVehicleKey);
    }

    [Fact]
    public async Task A_confirmation_after_the_paid_time_asks_for_a_refund_instead_of_starting_the_parking()
    {
        _clock.Advance(TimeSpan.FromMinutes(60));

        await Send(Body("SUCCESS"));

        var order = await LoadOrder();
        Assert.Equal((OrderStatus.Paid, RefundStatus.Requested, SessionStatus.Cancelled), (order.Status, order.RefundStatus, order.Session.Status));
        Assert.NotNull(order.RefundIdempotencyKey);
    }

    [Theory]
    [InlineData("REFUNDED", "transaction.status_changed", RefundStatus.Completed)]
    [InlineData("SUCCESS", "refund.failed", RefundStatus.Failed)]
    public async Task The_outcome_of_a_refund_is_saved_once_and_the_order_stays_paid(string pspStatus, string eventType, RefundStatus expected)
    {
        await Send(Body(pspStatus, eventType: eventType)); // nobody asked for a refund, so it changes nothing
        Assert.Equal((OrderStatus.PendingPayment, RefundStatus.None), StatusesOf(await LoadOrder()));
        _clock.Advance(TimeSpan.FromMinutes(60));
        await Send(Body("SUCCESS"));

        var responses = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Send(Body(pspStatus, eventType: eventType))));
        await Send(Body("SUCCESS")); // a late message about the payment

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        var order = await LoadOrder();
        Assert.Equal((OrderStatus.Paid, expected), StatusesOf(order));
        Assert.Equal(["REFUND NONE>REQUESTED", $"REFUND REQUESTED>{expected.ToString().ToUpperInvariant()}"], History(order).Where(h => h.StartsWith("REFUND")));
    }

    [Theory]
    [InlineData("changed body")]
    [InlineData("other secret")]
    [InlineData("no signature")]
    [InlineData("6 minutes old")]
    public async Task A_message_not_signed_by_the_psp_changes_nothing(string situation)
    {
        var request = Signed(Body("SUCCESS"), situation == "other secret" ? RequestSecret : WebhookSecret);
        switch (situation)
        {
            // An attacker turns a failed payment into a free parking.
            case "changed body": request = Signed(Body("FAILED")); request.Content = Json(Body("SUCCESS")); break;
            case "no signature": request.Headers.Remove(RequestSigner.SignatureHeader); break;
            case "6 minutes old": _clock.Advance(TimeSpan.FromMinutes(6)); break;
        }

        await AssertRefused(await _client.SendAsync(request), HttpStatusCode.Unauthorized, "invalid_signature");
    }

    [Fact]
    public async Task An_unknown_order_or_unexpected_content_is_refused()
    {
        await AssertRefused(await Send(Body("SUCCESS", orderId: "unknown")), HttpStatusCode.NotFound, "unknown_order");
        await AssertRefused(await Send(Body("AWAITING_PAYMENT")), HttpStatusCode.BadRequest, "invalid_request");
        await AssertRefused(await Send("not json"), HttpStatusCode.BadRequest, "invalid_request");
    }

    [Theory]
    [InlineData(1.00, "RSD", false)]
    [InlineData(120.00, "EUR", false)]
    [InlineData(120.00, "RSD", true)]
    public async Task A_payment_that_does_not_match_the_order_is_recorded_but_changes_nothing(
        decimal amount, string currency, bool anotherTransaction)
    {
        var body = Body("SUCCESS", amount: amount, currency: currency, transactionId: anotherTransaction ? "another" : null);

        // 200, because the PSP would otherwise repeat a message that can never be accepted.
        Assert.Equal(HttpStatusCode.OK, (await Send(body)).StatusCode);

        var order = await LoadOrder();
        Assert.Equal((OrderStatus.PendingPayment, SessionStatus.Pending), (order.Status, order.Session.Status));
        await using var db = database.CreateContext();
        Assert.Null((await db.InboxEvents.SingleAsync(e => e.MerchantOrderId == _orderId)).ProcessedAt);
    }

    [Fact]
    public async Task A_different_outcome_cannot_replace_the_first_one()
    {
        await Send(Body("FAILED"));

        Assert.Equal(HttpStatusCode.OK, (await Send(Body("SUCCESS"))).StatusCode);

        var order = await LoadOrder();
        Assert.Equal((OrderStatus.Failed, SessionStatus.Cancelled), (order.Status, order.Session.Status));
    }

    [Fact]
    public async Task Only_the_driver_of_the_order_sees_the_outcome()
    {
        await Send(Body("SUCCESS"));
        await using var db = database.CreateContext();
        var handler = new GetPaymentHandler(db, _clock);

        var mine = await handler.Handle(_userId, _orderId, default);
        var another = await handler.Handle(Guid.NewGuid(), _orderId, default);

        Assert.Equal((OrderStatus.Paid, SessionStatus.Active, 120m), (mine.Value.Status, mine.Value.SessionStatus, mine.Value.Amount));
        Assert.Equal("payment_not_found", another.Error?.Code);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _client.GetAsync($"/payments/{_orderId}")).StatusCode);
    }

    private async Task AssertRefused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var order = await LoadOrder();
        Assert.Equal((OrderStatus.PendingPayment, SessionStatus.Pending), (order.Status, order.Session.Status));
        await using var db = database.CreateContext();
        Assert.False(await db.InboxEvents.AnyAsync(e => e.MerchantOrderId == _orderId));
    }

    private string Body(string status, Guid? eventId = null, decimal amount = 120.00m, string currency = "RSD",
        string? transactionId = null, string? orderId = null, string eventType = "transaction.status_changed") =>
        JsonSerializer.Serialize(new
        {
            eventId = eventId ?? Guid.NewGuid(),
            eventType,
            occurredAt = Now,
            transaction = new
            {
                transactionId = transactionId ?? _transactionId,
                merchantOrderId = orderId ?? _orderId,
                status,
                amount,
                currency,
                paymentMethod = "CARD",
                globalTransactionId = _globalId,
                acquirerTimestamp = PaidAt,
                expiresAt = Now.AddMinutes(10),
                refund = eventType == "refund.failed" ? new { status = "FAILED", failureReason = "refused" } : null,
            },
        });

    private Task<HttpResponseMessage> Send(string body) => _client.SendAsync(Signed(body));

    private HttpRequestMessage Signed(string body, string secret = WebhookSecret)
    {
        var timestamp = RequestSigner.UnixTimestamp(_clock.GetUtcNow());
        var request = new HttpRequestMessage(HttpMethod.Post, Path) { Content = Json(body) };
        request.Headers.Add(RequestSigner.KeyIdHeader, "PARKING-001");
        request.Headers.Add(RequestSigner.TimestampHeader, timestamp);
        request.Headers.Add(RequestSigner.SignatureHeader, RequestSigner.Sign(
            Convert.FromBase64String(secret), RequestSigner.CanonicalString("POST", Path, timestamp, Encoding.UTF8.GetBytes(body))));
        return request;
    }

    private static (OrderStatus, RefundStatus) StatusesOf(ParkingOrder order) => (order.Status, order.RefundStatus);

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    private static IEnumerable<string> History(ParkingOrder order) => order.Session.StatusHistory
        .OrderBy(h => h.Id)
        .Select(h => $"{h.EntityType.ToString().ToUpperInvariant()} {h.FromStatus}>{h.ToStatus}");

    private async Task<ParkingOrder> LoadOrder()
    {
        await using var db = database.CreateContext();
        return await db.ParkingOrders.Include(o => o.Session).ThenInclude(s => s.StatusHistory)
            .SingleAsync(o => o.MerchantOrderId == _orderId);
    }

    private async Task CreatePendingOrder()
    {
        var created = Now.AddMinutes(-1).UtcDateTime;
        var user = new User
        {
            Id = _userId, Email = $"{_userId}@example.com", PasswordHash = "not-used", FullName = "Test User", CreatedAt = created,
        };
        var session = new ParkingSession
        {
            Id = Guid.NewGuid(), User = user, ZoneId = SeedData.Zone1Id, Status = SessionStatus.Pending, CreatedAt = created,
            Vehicle = new Vehicle { Id = Guid.NewGuid(), User = user, Plate = $"BG{Random.Shared.Next(100000, 999999)}" },
        };
        await using var db = database.CreateContext();
        db.ParkingOrders.Add(new ParkingOrder
        {
            Id = Guid.NewGuid(), MerchantOrderId = _orderId, Session = session, OrderType = OrderType.New, Amount = 120m,
            Currency = "RSD", DurationMinutes = 60, Status = OrderStatus.PendingPayment, IdempotencyKey = Guid.NewGuid().ToString(),
            PspTransactionId = _transactionId, ExpiresAt = Now.AddMinutes(9).UtcDateTime, CreatedAt = created,
        });
        await db.SaveChangesAsync();
    }
}
