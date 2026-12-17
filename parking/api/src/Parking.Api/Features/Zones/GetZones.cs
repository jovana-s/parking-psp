using Microsoft.EntityFrameworkCore;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Zones;

public sealed record ZoneResponse(
    Guid Id,
    string Code,
    string Name,
    ZoneKind Kind,
    string Currency,
    int MinMinutes,
    int MaxMinutes,
    int StepMinutes,
    TimeOnly BillingStart,
    TimeOnly BillingEnd,
    string[] BillingDays,
    bool ExtensionAllowed,
    int MaxExtensions,
    int MaxExtensionMinutes,
    List<TariffResponse> Tariffs);

public sealed record TariffResponse(string[] Days, TimeOnly From, TimeOnly To, decimal Price, int UnitMinutes);

public sealed class GetZonesHandler(ParkingDbContext db)
{
    public async Task<List<ZoneResponse>> Handle(CancellationToken ct)
    {
        var zones = await db.Zones
            .AsNoTracking()
            .Where(z => z.IsActive && z.Rule != null)
            .Include(z => z.Rule)
            .Include(z => z.Tariffs)
            .OrderBy(z => z.Code)
            .ToListAsync(ct);

        return zones.Select(z => new ZoneResponse(
                z.Id, z.Code, z.Name, z.Kind, z.Currency,
                z.Rule!.MinMinutes, z.Rule.MaxMinutes, z.Rule.StepMinutes,
                z.Rule.BillingStart, z.Rule.BillingEnd, DayNames(z.Rule.BillingDays),
                z.Rule.ExtensionAllowed, z.Rule.MaxExtensions, z.Rule.MaxExtensionMinutes,
                z.Tariffs
                    .OrderBy(t => t.TimeFrom)
                    .Select(t => new TariffResponse(DayNames(t.Days), t.TimeFrom, t.TimeTo, t.Price, t.UnitMinutes))
                    .ToList()))
            .ToList();
    }

    // E.g. ["Mon", "Tue"] instead of the bit mask 3.
    private static string[] DayNames(WeekDays days) =>
        [.. Enum.GetValues<WeekDays>().Where(d => int.IsPow2((int)d) && days.HasFlag(d)).Select(d => d.ToString())];
}
