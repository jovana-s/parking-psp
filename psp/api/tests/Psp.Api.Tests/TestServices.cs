using Microsoft.Extensions.DependencyInjection;
using Psp.Api.Features.Refunds;
using Psp.Api.Features.StatusChecks;

namespace Psp.Api.Tests;

internal static class TestServices
{
    /// <summary>
    /// The database is shared by all tests, so the background jobs of one test would also change the transactions of others.
    /// </summary>
    public static IServiceCollection RemoveWorkers(this IServiceCollection services)
    {
        services.Remove(services.Single(s => s.ImplementationType == typeof(StatusCheckWorker)));
        services.Remove(services.Single(s => s.ImplementationType == typeof(RefundWorker)));
        return services;
    }
}
