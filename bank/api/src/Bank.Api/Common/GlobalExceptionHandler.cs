using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Common;

/// <summary>Turns unhandled exceptions into problem responses. The details are only logged, never sent to the client.</summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var (status, title) = exception switch
        {
            BadHttpRequestException badRequest => (badRequest.StatusCode, "The request is not valid."),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict, "The data was changed by another request. Please try again."),
            _ => (StatusCodes.Status500InternalServerError, "An unexpected error occurred."),
        };

        var level = status >= StatusCodes.Status500InternalServerError ? LogLevel.Error : LogLevel.Warning;
        // The same ID is in the response, so a reported error can be found in the log.
        var traceId = Activity.Current?.Id ?? context.TraceIdentifier;
        // The route instead of the address: the address of a payment page contains the payment ID, which gives access to it.
        var endpoint = context.Features.Get<IExceptionHandlerFeature>()?.Endpoint as RouteEndpoint;
        var route = endpoint?.RoutePattern.RawText ?? "unknown route";
        logger.Log(level, exception, "{Method} {Route} failed with status {Status} (traceId {TraceId})",
            context.Request.Method, route, status, traceId);

        context.Response.StatusCode = status;

        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails { Status = status, Title = title },
        });
    }
}

public static class ErrorHandlingExtensions
{
    public static IServiceCollection AddErrorHandling(this IServiceCollection services) =>
        services.AddProblemDetails().AddExceptionHandler<GlobalExceptionHandler>();

    /// <summary>Must be the first middleware, so that it covers everything after it.</summary>
    public static IApplicationBuilder UseErrorHandling(this IApplicationBuilder app) =>
        app.UseExceptionHandler().UseStatusCodePages();
}
