using Parking.Api.Features.Vehicles;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Tests.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.Vehicles;

[Collection(DatabaseCollection.Name)]
public class VehicleTests(DatabaseFixture database)
{
    [Fact]
    public async Task The_same_plate_cannot_be_added_twice_in_any_format()
    {
        await using var db = database.CreateContext();
        var userId = await CreateUser(db);

        var first = await new AddVehicleHandler(db, TimeProvider.System).Handle(userId, new AddVehicleCommand("bg 123-ab"), default);
        await using var db2 = database.CreateContext();
        var second = await new AddVehicleHandler(db2, TimeProvider.System).Handle(userId, new AddVehicleCommand("BG123AB"), default);

        Assert.Equal("BG123AB", first.Value.Plate);
        Assert.Equal("plate_taken", second.Error?.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" - ")]
    [InlineData("BG 123 AB 4567890")]
    [InlineData("BG<script>")]
    public async Task Invalid_plates_are_rejected(string? plate)
    {
        await using var db = database.CreateContext();

        var result = await new AddVehicleHandler(db, TimeProvider.System).Handle(Guid.NewGuid(), new AddVehicleCommand(plate), default);

        Assert.Equal("plate_invalid", result.Error?.Code);
    }

    [Fact]
    public async Task Users_see_only_their_own_vehicles()
    {
        await using var db = database.CreateContext();
        var ana = await CreateUser(db);
        var marko = await CreateUser(db);
        var add = new AddVehicleHandler(db, TimeProvider.System);
        await add.Handle(ana, new AddVehicleCommand("NS111AA"), default);
        await add.Handle(marko, new AddVehicleCommand("NS222BB"), default);

        var vehicles = await new GetVehiclesHandler(db).Handle(ana, default);

        Assert.Equal("NS111AA", Assert.Single(vehicles).Plate);
    }

    private static async Task<Guid> CreateUser(ParkingDbContext db)
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Email = $"{Guid.NewGuid()}@example.com",
            PasswordHash = "not-used",
            FullName = "Test User",
            CreatedAt = DateTime.UtcNow,
        };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user.Id;
    }
}
