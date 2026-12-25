using System.Security.Claims;
using Parking.Api.Infrastructure.Security;

namespace Parking.Api.Features.Payments;

public static class PaymentEndpoints
{
    public static IEndpointRouteBuilder MapPaymentEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/payments/{merchantOrderId}", async (
                string merchantOrderId, ClaimsPrincipal user, GetPaymentHandler handler, CancellationToken ct) =>
                (await handler.Handle(user.GetUserId(), merchantOrderId, ct)).ToHttpResult(Results.Ok))
            .WithTags("Payments")
            .Produces<PaymentResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        // The address the parking system gave the PSP at registration. Anonymous only for the drivers' login: the caller is
        // the PSP, and the handler checks its signature before anything else.
        app.MapPost("/psp/webhooks", (HttpRequest request, ReceiveWebhookHandler handler, CancellationToken ct) => handler.Handle(request, ct))
            .AllowAnonymous()
            .WithTags("Payments");

        return app;
    }
}
