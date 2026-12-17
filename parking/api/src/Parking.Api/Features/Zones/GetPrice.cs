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

        return result.Error switch
        {
            null => result.Quote!,
            PricingError.DurationNotAllowed => new Error(ErrorType.Validation, "duration_not_allowed",
                $"Choose between {zone.Rule!.MinMinutes} and {zone.Rule.MaxMinutes} minutes, in steps of {zone.Rule.StepMinutes}."),
            PricingError.OutsideBillingHours => new Error(ErrorType.Validation, "outside_billing_hours",
                $"Parking in this zone is free now. Billing hours are {zone.Rule!.BillingStart:HH\\:mm}-{zone.Rule.BillingEnd:HH\\:mm}."),
            _ => throw new InvalidOperationException($"Unknown pricing error {result.Error}."),
        };
    }
}
