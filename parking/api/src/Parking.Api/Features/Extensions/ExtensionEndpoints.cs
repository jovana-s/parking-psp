using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Parking.Api.Features.Payments;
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

        group.MapPost("/extensions", async (
                Guid sessionId,
                ExtendSessionCommand command,
                [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
                ClaimsPrincipal user,
                ExtendSessionHandler handler,
                CancellationToken ct) =>
                (await handler.Handle(user.GetUserId(), sessionId, idempotencyKey, command, ct)).ToHttpResult(payment =>
                    Results.Json(payment, statusCode: StatusCodes.Status201Created)))
            .Produces<PaymentLinkResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }
}
