using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Parking.Api.Features.Payments;
using Parking.Api.Infrastructure.Security;

namespace Parking.Api.Features.Sessions;

public static class SessionEndpoints
{
    public static IEndpointRouteBuilder MapSessionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/sessions").WithTags("Sessions");

        group.MapGet("/", async (ClaimsPrincipal user, GetSessionsHandler handler, CancellationToken ct) =>
                Results.Ok(await handler.Handle(user.GetUserId(), ct)))
            .Produces<List<SessionResponse>>();

        group.MapPost("/", async (
                StartSessionCommand command,
                [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
                ClaimsPrincipal user,
                StartSessionHandler handler,
                CancellationToken ct) =>
                (await handler.Handle(user.GetUserId(), idempotencyKey, command, ct)).ToHttpResult(session =>
                    Results.Json(session, statusCode: StatusCodes.Status201Created)))
            .Produces<PaymentLinkResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return app;
    }
}
