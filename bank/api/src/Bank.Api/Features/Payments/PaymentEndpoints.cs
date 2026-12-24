using System.Security.Claims;
using Bank.Api.Infrastructure.Security;

namespace Bank.Api.Features.Payments;

public static class PaymentEndpoints
{
    /// <summary>Called by PSPs. Every request must be signed (fallback policy), and the PSP comes from the signature.</summary>
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/payments").WithTags("Payments");

        group.MapPost("/", async (OpenPaymentCommand command, ClaimsPrincipal psp, OpenPaymentHandler handler, CancellationToken ct) =>
                (await handler.Handle(psp.GetPspClientId(), command, ct)).ToHttpResult(result =>
                    Results.Json(result.Payment, statusCode: result.Created ? StatusCodes.Status201Created : StatusCodes.Status200OK)))
            .Produces<OpenPaymentResponse>(StatusCodes.Status201Created)
            .Produces<OpenPaymentResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}
