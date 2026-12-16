using System.Security.Claims;
using Parking.Api.Infrastructure.Security;

namespace Parking.Api.Features.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/auth").WithTags("Auth");

        group.MapPost("/register", async (RegisterCommand command, RegisterHandler handler, CancellationToken ct) =>
                (await handler.Handle(command, ct)).ToHttpResult(response =>
                    Results.Json(response, statusCode: StatusCodes.Status201Created)))
            .AllowAnonymous()
            .Produces<RegisterResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/login", async (
                LoginCommand command, LoginHandler handler, AuthCookie cookie, HttpResponse response, CancellationToken ct) =>
                (await handler.Handle(command, ct)).ToHttpResult(login =>
                {
                    cookie.Append(response, login.Token);
                    return Results.Ok(login.User);
                }))
            .AllowAnonymous()
            .Produces<UserResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        // Anonymous, so that it also works when the token has already expired.
        group.MapPost("/logout", (AuthCookie cookie, HttpResponse response) =>
            {
                cookie.Delete(response);
                return Results.NoContent();
            })
            .AllowAnonymous()
            .Produces(StatusCodes.Status204NoContent);

        group.MapGet("/current-user", async (ClaimsPrincipal principal, GetCurrentUserHandler handler, CancellationToken ct) =>
                (await handler.Handle(principal.GetUserId(), ct)).ToHttpResult(Results.Ok))
            .Produces<UserResponse>()
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        return app;
    }
}
