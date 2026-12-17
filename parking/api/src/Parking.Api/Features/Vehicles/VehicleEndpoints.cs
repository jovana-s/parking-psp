using System.Security.Claims;
using Parking.Api.Infrastructure.Security;

namespace Parking.Api.Features.Vehicles;

public static class VehicleEndpoints
{
    public static IEndpointRouteBuilder MapVehicleEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/vehicles").WithTags("Vehicles");

        group.MapGet("/", async (ClaimsPrincipal user, GetVehiclesHandler handler, CancellationToken ct) =>
                Results.Ok(await handler.Handle(user.GetUserId(), ct)))
            .Produces<List<VehicleResponse>>();

        group.MapPost("/", async (AddVehicleCommand command, ClaimsPrincipal user, AddVehicleHandler handler, CancellationToken ct) =>
                (await handler.Handle(user.GetUserId(), command, ct)).ToHttpResult(vehicle =>
                    Results.Json(vehicle, statusCode: StatusCodes.Status201Created)))
            .Produces<VehicleResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
