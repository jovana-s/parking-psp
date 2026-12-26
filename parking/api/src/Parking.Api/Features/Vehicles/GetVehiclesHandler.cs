using Microsoft.EntityFrameworkCore;
using Parking.Api.Infrastructure.Persistence;

namespace Parking.Api.Features.Vehicles;

public sealed class GetVehiclesHandler(ParkingDbContext db)
{
    public Task<List<VehicleResponse>> Handle(Guid userId, CancellationToken ct) =>
        db.Vehicles
            .Where(v => v.UserId == userId)
            .OrderBy(v => v.Plate)
            .Select(v => new VehicleResponse(v.Id, v.Plate))
            .ToListAsync(ct);
}
