using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Psp.BankIntegration;

public static class BankCallbackEndpoints
{
    /// <summary>
    /// The address the PSP gave the bank at registration. Anonymous only for the merchants' authentication: the caller is
    /// the bank, and the handler checks its signature before anything else.
    /// </summary>
    public static IEndpointRouteBuilder MapBankCallbacks(this IEndpointRouteBuilder app)
    {
        app.MapPost("/bank/callbacks", (HttpRequest request, BankCallbackHandler handler, CancellationToken ct) => handler.Handle(request, ct))
            .AllowAnonymous()
            .WithTags("Bank");
        return app;
    }
}
