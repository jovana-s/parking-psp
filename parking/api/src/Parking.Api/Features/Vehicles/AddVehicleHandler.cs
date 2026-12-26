using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Vehicles;

public sealed record AddVehicleCommand(string? Plate);

public sealed record VehicleResponse(Guid Id, string Plate);

public sealed class AddVehicleHandler(ParkingDbContext db, TimeProvider clock)
{
    private const int MinPlateLength = 2;

    public async Task<Result<VehicleResponse>> Handle(Guid userId, AddVehicleCommand command, CancellationToken ct)
    {
        var plate = Vehicle.NormalizePlate(command.Plate);

        if (plate.Length is < MinPlateLength or > Vehicle.MaxPlateLength || !plate.All(char.IsLetterOrDigit))
        {
            return new Error(ErrorType.Validation, "plate_invalid",
                $"Enter a licence plate with {MinPlateLength} to {Vehicle.MaxPlateLength} letters and digits.");
        }

        var vehicle = new Vehicle { Id = Guid.CreateVersion7(clock.GetUtcNow()), UserId = userId, Plate = plate };
        db.Vehicles.Add(vehicle);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey())
        {
            return new Error(ErrorType.Conflict, "plate_taken", "You have already added this licence plate.");
        }

        return new VehicleResponse(vehicle.Id, vehicle.Plate);
    }
}
