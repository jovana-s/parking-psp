using Microsoft.EntityFrameworkCore;
using Parking.Api.Common;
using Parking.Api.Infrastructure.Persistence;
using Parking.Domain;

namespace Parking.Api.Features.Extensions;

/// <summary>
/// What the driver can choose when extending a session: every allowed duration with its price and the new end of parking.
/// The order calculates the price again, so this is only shown to the driver.
/// </summary>
public sealed class GetExtensionOptionsHandler(ParkingDbContext db, TimeProvider clock)
{
    public async Task<Result<List<PriceQuote>>> Handle(Guid userId, Guid sessionId, CancellationToken ct)
    {
        // Another driver's session looks the same as one that does not exist.
        var session = await db.ParkingSessions
            .AsNoTracking()
            .Include(s => s.Extensions)
            .Include(s => s.Zone).ThenInclude(z => z.Rule)
            .Include(s => s.Zone).ThenInclude(z => z.Tariffs)
            .SingleOrDefaultAsync(s => s.Id == sessionId && s.UserId == userId, ct);

        if (session is null)
        {
            return new Error(ErrorType.NotFound, "session_not_found", "The parking session does not exist.");
        }

        var result = ExtensionCalculator.Calculate(session, session.Zone, clock.GetUtcNow().UtcDateTime);

        if (result.Error is { } error)
        {
            return error.ToError(session.Zone.Rule!);
        }

        return result.Quotes.ToList();
    }
}
