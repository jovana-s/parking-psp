using Parking.Domain;

namespace Parking.Api.Features.Zones;

public static class ZoneEndpoints
{
    public static IEndpointRouteBuilder MapZoneEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/zones").WithTags("Zones");

        group.MapGet("/", async (GetZonesHandler handler, CancellationToken ct) =>
                Results.Ok(await handler.Handle(ct)))
            .Produces<List<ZoneResponse>>();

        group.MapGet("/{zoneId:guid}/price", async (Guid zoneId, int minutes, GetPriceHandler handler, CancellationToken ct) =>
                (await handler.Handle(zoneId, minutes, ct)).ToHttpResult(Results.Ok))
            .Produces<PriceQuote>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }
}
