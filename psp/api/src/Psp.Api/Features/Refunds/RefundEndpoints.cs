using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Psp.Api.Features.Transactions;
using Psp.Api.Infrastructure.Security;

namespace Psp.Api.Features.Refunds;

public static class RefundEndpoints
{
    /// <summary>Called by merchants. Every request must be signed (fallback policy), and the merchant comes from the signature.</summary>
    public static IEndpointRouteBuilder MapRefundEndpoints(this IEndpointRouteBuilder app)
    {
        // 202: the refund is accepted, and the merchant learns from the webhook whether the money was given back.
        app.MapPost("/api/v1/refunds", async (
                    [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
                    RequestRefundCommand command, ClaimsPrincipal merchant, RequestRefundHandler handler, CancellationToken ct) =>
                (await handler.Handle(merchant.GetClientId(), idempotencyKey, command, ct)).ToHttpResult(refund => Results.Accepted(value: refund)))
            .WithTags("Refunds")
            .Produces<RefundDetails>(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);
        return app;
    }
}
