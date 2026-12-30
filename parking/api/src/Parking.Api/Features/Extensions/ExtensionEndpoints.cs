using System.Security.Claims;
using Parking.Api.Infrastructure.Security;
using Parking.Domain;

namespace Parking.Api.Features.Extensions;

public static class ExtensionEndpoints
{
    public static IEndpointRouteBuilder MapExtensionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/sessions/{sessionId:guid}").WithTags("Extensions");

        group.MapGet("/extension-options", async (
                    Guid sessionId, ClaimsPrincipal user, GetExtensionOptionsHandler handler, CancellationToken ct) =>
                (await handler.Handle(user.GetUserId(), sessionId, ct)).ToHttpResult(Results.Ok))
            .Produces<List<PriceQuote>>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }
}
