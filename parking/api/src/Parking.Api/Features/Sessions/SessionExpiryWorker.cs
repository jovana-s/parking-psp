namespace Parking.Api.Features.Sessions;

/// <summary>Closes expired sessions every 30 seconds.</summary>
public sealed class SessionExpiryWorker(
    IServiceScopeFactory scopes, TimeProvider clock, ILogger<SessionExpiryWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                bool mayHaveMore;
                do
                {
                    await using var scope = scopes.CreateAsyncScope();
                    mayHaveMore = await scope.ServiceProvider.GetRequiredService<SessionExpiry>().CloseBatch(stoppingToken);
                }
                while (mayHaveMore);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // E.g. the database is not available for a moment: the sessions wait for the next round.
                logger.LogError(exception, "Expired sessions could not be closed");
            }
        }
    }
}
