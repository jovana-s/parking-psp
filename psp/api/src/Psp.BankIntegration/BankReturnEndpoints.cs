using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Psp.Plugins.Abstractions;

namespace Psp.BankIntegration;

public static class BankReturnEndpoints
{
    /// <summary>
    /// Where the bank sends the customer after the payment. Not signed, because it comes through the customer's browser, so
    /// it only finds the transaction by the bank's random payment ID and never changes its status.
    /// </summary>
    public static IEndpointRouteBuilder MapBankReturns(this IEndpointRouteBuilder app)
    {
        app.MapGet("/payments/return", async (
                string? paymentId, HttpResponse response, BankRequestStore requests, ICustomerReturnHandler returns, CancellationToken ct) =>
            {
                // The next address contains the payment token, so it is neither cached nor passed on in the Referer header.
                response.Headers.CacheControl = "no-store";
                response.Headers["Referrer-Policy"] = "no-referrer";

                var request = string.IsNullOrEmpty(paymentId) ? null : await requests.FindByPaymentId(paymentId, ct);
                var page = request is null ? null : await returns.FindNextPage(request.TransactionId, ct);
                return page is null
                    ? Results.Problem(title: "The payment does not exist.", statusCode: StatusCodes.Status404NotFound,
                        extensions: new Dictionary<string, object?> { ["code"] = "payment_not_found" })
                    : Results.LocalRedirect(page);
            })
            .AllowAnonymous()
            .WithTags("Bank");
        return app;
    }
}
