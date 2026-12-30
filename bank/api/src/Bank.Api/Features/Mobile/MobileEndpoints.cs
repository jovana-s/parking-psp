using System.Security.Claims;
using Bank.Api.Infrastructure.Security;

namespace Bank.Api.Features.Mobile;

public static class MobileEndpoints
{
    /// <summary>Called by the bank's mobile app. The customer comes only from the token.</summary>
    public static IEndpointRouteBuilder MapMobileEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/mobile").WithTags("Mobile app").RequireAuthorization(CustomerAuthentication.Policy);

        group.MapPost("/login", async (LoginCommand command, LoginHandler handler, CancellationToken ct) =>
                (await handler.Handle(command, ct)).ToHttpResult(Results.Ok))
            .AllowAnonymous()
            .Produces<LoginResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // POST although it only reads: the text of the code does not belong in an address, which ends up in logs.
        group.MapPost("/qr-payments/scan", async (ScanQrCodeQuery query, ClaimsPrincipal customer, ScanQrCodeHandler handler, CancellationToken ct) =>
                (await handler.Handle(customer.GetCustomerId(), query, ct)).ToHttpResult(Results.Ok))
            .Produces<ScannedPayment>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapPost("/qr-payments/pay", async (PayByQrCodeCommand command, ClaimsPrincipal customer, PayByQrCodeHandler handler, CancellationToken ct) =>
                (await handler.Handle(customer.GetCustomerId(), command, ct)).ToHttpResult(Results.Ok))
            .Produces<QrPaymentResult>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        return app;
    }
}
