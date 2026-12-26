using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Psp.Api.Infrastructure.Security;

namespace Psp.Api.Features.Transactions;

public static class TransactionEndpoints
{
    /// <summary>Called by merchants. Every request must be signed (fallback policy), and the merchant comes from the signature.</summary>
    public static IEndpointRouteBuilder MapTransactionEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/transactions").WithTags("Transactions");

        group.MapPost("/", async (
                InitTransactionCommand command,
                [FromHeader(Name = "Idempotency-Key")] string? idempotencyKey,
                ClaimsPrincipal merchant,
                InitTransactionHandler handler,
                CancellationToken ct) =>
                (await handler.Handle(merchant.GetClientId(), idempotencyKey, command, ct)).ToHttpResult(result =>
                    Results.Json(result.Transaction, statusCode: result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK)))
            .Produces<InitTransactionResponse>(StatusCodes.Status201Created)
            .Produces<InitTransactionResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/", async (
                    [AsParameters] GetTransactionQuery query, ClaimsPrincipal merchant, GetTransactionHandler handler, CancellationToken ct) =>
                (await handler.Handle(merchant.GetClientId(), query, ct)).ToHttpResult(Results.Ok))
            .Produces<TransactionDetails>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}
