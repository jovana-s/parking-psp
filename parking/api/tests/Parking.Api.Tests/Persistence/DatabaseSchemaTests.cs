using Microsoft.EntityFrameworkCore;
using MySqlConnector;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.Persistence;

[Collection(DatabaseCollection.Name)]
public class DatabaseSchemaTests(DatabaseFixture database)
{
    [Fact]
    public async Task Migrations_insert_zones_with_rules_and_tariffs()
    {
        await using var db = database.CreateContext();

        var zones = await db.Zones.Include(z => z.Rule).Include(z => z.Tariffs).ToListAsync();

        Assert.Equal(5, zones.Count);
        Assert.All(zones, zone =>
        {
            Assert.NotNull(zone.Rule);
            Assert.NotEmpty(zone.Tariffs);
            Assert.All(zone.Tariffs, tariff => Assert.Equal(zone.Currency, tariff.Currency));
        });
    }

    [Fact]
    public async Task Two_users_cannot_have_the_same_email()
    {
        var email = $"{Guid.NewGuid()}@example.com";
        await using var db = database.CreateContext();
        db.Users.AddRange(NewUser(email), NewUser(email));

        await AssertDuplicateKey(db);
    }

    [Theory]
    [InlineData(SessionStatus.Pending)]
    [InlineData(SessionStatus.Active)]
    public async Task Vehicle_cannot_have_two_open_sessions(SessionStatus status)
    {
        await using var db = database.CreateContext();
        var vehicle = NewVehicle();
        db.ParkingSessions.Add(NewSession(vehicle, status));
        await db.SaveChangesAsync();

        db.ParkingSessions.Add(NewSession(vehicle, SessionStatus.Pending));

        await AssertDuplicateKey(db);
    }

    [Theory]
    [InlineData(SessionStatus.Expired)]
    [InlineData(SessionStatus.Cancelled)]
    public async Task Vehicle_can_have_a_new_session_after_the_previous_one_is_closed(SessionStatus status)
    {
        await using var db = database.CreateContext();
        var vehicle = NewVehicle();
        db.ParkingSessions.Add(NewSession(vehicle, status));
        await db.SaveChangesAsync();

        db.ParkingSessions.Add(NewSession(vehicle, SessionStatus.Pending));
        await db.SaveChangesAsync();

        Assert.Equal(2, await db.ParkingSessions.CountAsync(s => s.VehicleId == vehicle.Id));
    }

    private static async Task AssertDuplicateKey(ParkingDbContext db)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var inner = Assert.IsType<MySqlException>(exception.InnerException);
        Assert.Equal(MySqlErrorCode.DuplicateKeyEntry, inner.ErrorCode);
    }

    private static User NewUser(string email) => new()
    {
        Id = Guid.NewGuid(),
        Email = email,
        PasswordHash = "hash",
        FullName = "Test User",
        CreatedAt = DateTime.UtcNow,
    };

    private static Vehicle NewVehicle() => new()
    {
        Id = Guid.NewGuid(),
        Plate = "BG123AA",
        User = NewUser($"{Guid.NewGuid()}@example.com"),
    };

    private static ParkingSession NewSession(Vehicle vehicle, SessionStatus status) => new()
    {
        Id = Guid.NewGuid(),
        User = vehicle.User,
        Vehicle = vehicle,
        ZoneId = SeedData.Zone1Id,
        Status = status,
        CreatedAt = DateTime.UtcNow,
    };
}
