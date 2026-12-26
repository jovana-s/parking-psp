namespace Psp.Api.Features.StatusChecks;

/// <summary>
/// Every 5 seconds: takes the transactions that are due (<see cref="DueTransactions"/>) and checks each of them
/// (<see cref="TransactionStatusChecker"/>). When a check is due is saved in the database, so nothing is forgotten when
/// the PSP restarts, and several instances share the work.
/// </summary>
public sealed class StatusCheckWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<StatusCheckWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                while (await TakeDue(stoppingToken) is { Count: > 0 } transactionIds)
                {
                    await Task.WhenAll(transactionIds.Select(id => Check(id, stoppingToken)));
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // E.g. the database is not available for a moment: the transactions wait for the next round.
                logger.LogError(exception, "Due status checks could not be made");
            }
        }
    }

    private async Task<IReadOnlyList<Guid>> TakeDue(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DueTransactions>().Take(ct);
    }

    // Every check has its own scope, because they run at the same time and a database context can do only one thing at a time.
    private async Task Check(Guid transactionId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TransactionStatusChecker>().Check(transactionId, ct);
    }
}

public static class StatusCheckExtensions
{
    public static IServiceCollection AddStatusChecks(this IServiceCollection services) => services
        .AddScoped<DueTransactions>()
        .AddScoped<TransactionStatusChecker>()
        .AddHostedService<StatusCheckWorker>();
}
