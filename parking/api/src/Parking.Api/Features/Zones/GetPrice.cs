using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Zones;

/// <summary>The price of parking that starts now. The order calculates it again, so this is only shown to the user.</summary>
public sealed class GetPriceHandler(ParkingDbContext db, TimeProvider clock)
{
    public async Task<Result<PriceQuote>> Handle(Guid zoneId, int minutes, CancellationToken ct)
    {
        var zone = await db.Zones
            .AsNoTracking()
            .Include(z => z.Rule)
            .Include(z => z.Tariffs)
            .SingleOrDefaultAsync(z => z.Id == zoneId && z.IsActive && z.Rule != null, ct);

        if (zone is null)
        {
            return new Error(ErrorType.NotFound, "zone_not_found", "The parking zone does not exist.");
        }

        var result = PriceCalculator.Calculate(zone, clock.GetUtcNow().UtcDateTime, minutes);

        if (result.Error is { } error)
        {
            return error.ToError(zone.Rule!);
        }

        return result.Quote!;
    }
}
