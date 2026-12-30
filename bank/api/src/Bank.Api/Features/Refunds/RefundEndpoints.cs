using System.Security.Claims;
using Bank.Api.Infrastructure.Security;
using Microsoft.AspNetCore.Mvc;

namespace Bank.Api.Features.Refunds;

public static class RefundEndpoints
{
    /// <summary>Called by PSPs. Every request must be signed (fallback policy), and the PSP comes from the signature.</summary>
    public static IEndpointRouteBuilder MapRefundEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/v1/refunds", async (
                    [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
                    RefundPaymentCommand command, ClaimsPrincipal psp, RefundPaymentHandler handler, CancellationToken ct) =>
                (await handler.Handle(psp.GetPspClientId(), idempotencyKey, command, ct)).ToHttpResult(Results.Ok))
            .WithTags("Refunds")
            .Produces<RefundResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return app;
    }
}
