namespace Psp.Api.Features.Refunds;

/// <summary>
/// Every 5 seconds: takes the refunds that are due (<see cref="DueRefunds"/>) and sends each of them (<see cref="RefundSender"/>).
/// When a refund is due is saved in the database, so nothing is forgotten when the PSP restarts, and several instances share the work.
/// </summary>
public sealed class RefundWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<RefundWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                while (await TakeDue(stoppingToken) is { Count: > 0 } refundIds)
                {
                    await Task.WhenAll(refundIds.Select(id => Send(id, stoppingToken)));
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // E.g. the database is not available for a moment: the refunds wait for the next round.
                logger.LogError(exception, "Due refunds could not be sent");
            }
        }
    }

    private async Task<IReadOnlyList<Guid>> TakeDue(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DueRefunds>().Take(ct);
    }

    // Every refund has its own scope, because they run at the same time and a database context can do only one thing at a time.
    private async Task Send(Guid refundId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<RefundSender>().Send(refundId, ct);
    }
}

public static class RefundExtensions
{
    public static IServiceCollection AddRefunds(this IServiceCollection services) => services
        .AddScoped<RequestRefundHandler>()
        .AddScoped<DueRefunds>()
        .AddScoped<RefundSender>()
        .AddHostedService<RefundWorker>();
}
