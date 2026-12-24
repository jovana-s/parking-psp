using System.Threading.Channels;

namespace Bank.Api.Features.Callbacks;

/// <summary>
/// Outcomes waiting to be sent to PSPs. Only in memory: if the bank stops, they are lost, and the PSP learns the outcome by
/// asking for the status. The outcome itself is always safe in the database.
/// </summary>
public sealed class CallbackQueue
{
    private readonly Channel<Guid> _transactionIds = Channel.CreateUnbounded<Guid>();

    /// <summary>Called after the outcome is committed, so the PSP is never told about something that did not happen.</summary>
    public void Enqueue(Guid bankTransactionId) => _transactionIds.Writer.TryWrite(bankTransactionId);

    public IAsyncEnumerable<Guid> ReadAll(CancellationToken ct) => _transactionIds.Reader.ReadAllAsync(ct);
}

/// <summary>Sends the queued outcomes in the background, so the customer does not wait for the PSP.</summary>
public sealed class CallbackWorker(CallbackQueue queue, IServiceScopeFactory scopes, ILogger<CallbackWorker> logger) : BackgroundService
{
    /// <summary>A slow PSP must not hold back the callbacks of the others.</summary>
    private const int MaxParallel = 16;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Parallel.ForEachAsync(
            queue.ReadAll(stoppingToken),
            new ParallelOptions { MaxDegreeOfParallelism = MaxParallel, CancellationToken = stoppingToken },
            async (transactionId, ct) =>
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<CallbackSender>().Send(transactionId, ct);
                }
                catch (Exception exception) when (!ct.IsCancellationRequested)
                {
                    // One failed callback must not stop the others.
                    logger.LogError(exception, "The callback of bank transaction {TransactionId} could not be sent", transactionId);
                }
            });
}
