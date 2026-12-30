using Microsoft.Extensions.DependencyInjection;
using Parking.Api.Features.Refunds;
using Parking.Api.Features.StatusChecks;

namespace Parking.Api.Tests;

internal static class TestServices
{
    /// <summary>
    /// The database is shared by all tests, so the background jobs of one test would also change the orders of others.
    /// </summary>
    public static IServiceCollection RemoveWorkers(this IServiceCollection services)
    {
        services.Remove(services.Single(s => s.ImplementationType == typeof(StatusCheckWorker)));
        services.Remove(services.Single(s => s.ImplementationType == typeof(RefundWorker)));
        return services;
    }
}
