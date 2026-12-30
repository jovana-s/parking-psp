using Microsoft.Extensions.Time.Testing;
using Parking.Api.Common;
using Parking.Api.Features.Extensions;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Tests.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.Extensions;

[Collection(DatabaseCollection.Name)]
public class GetExtensionOptionsTests(DatabaseFixture database)
{
    // Thursday 17 December 2026, 10:00 in Belgrade: the red zone costs 120 RSD per hour.
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task The_driver_gets_every_allowed_duration_with_its_price()
    {
        var session = await AddActiveSession(SeedData.Zone1Id);

        var result = await Handle(session.UserId, session.Id);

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

        Assert.Equal("session_not_found", (await Handle(hospital.UserId, session.Id)).Error?.Code);
        Assert.Equal("extension_not_allowed", (await Handle(hospital.UserId, hospital.Id)).Error?.Code);
    }

    private async Task<Result<List<PriceQuote>>> Handle(Guid userId, Guid sessionId)
    {
        await using var db = database.CreateContext();
        return await new GetExtensionOptionsHandler(db, _clock).Handle(userId, sessionId, CancellationToken.None);
    }

    private async Task<ParkingSession> AddActiveSession(Guid zoneId)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var userId = Guid.NewGuid();
        var user = new User { Id = userId, Email = $"{userId}@example.com", PasswordHash = "not-used", FullName = "Test User", CreatedAt = now };
        var session = new ParkingSession
        {
            Id = Guid.NewGuid(), User = user, UserId = userId, ZoneId = zoneId, Status = SessionStatus.Active,
            StartsAt = now.AddMinutes(-30), EndsAt = now.AddMinutes(30), CreatedAt = now.AddMinutes(-30),
            Vehicle = new Vehicle { Id = Guid.NewGuid(), User = user, Plate = $"BG{Random.Shared.Next(100000, 999999)}" },
        };
        await using var db = database.CreateContext();
        db.ParkingSessions.Add(session);
        await db.SaveChangesAsync();
        return session;
    }
}
