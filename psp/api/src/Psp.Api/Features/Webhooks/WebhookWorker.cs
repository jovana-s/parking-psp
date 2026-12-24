using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Psp.Api.Infrastructure.Persistence;
using Psp.Domain;

namespace Psp.Api.Features.Webhooks;

/// <summary>
/// Looks for due messages every second and sends them. Every merchant has its own task, so a slow or unreachable merchant
/// holds back only its own messages, and payments never wait for any merchant.
/// </summary>
public sealed class WebhookWorker(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WebhookWorker> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var running = new Dictionary<Guid, Task>();
        using var timer = new PeriodicTimer(Interval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var finished in running.Where(r => r.Value.IsCompleted).Select(r => r.Key).ToList())
            {
                running.Remove(finished);
            }

            try
            {
                foreach (var clientId in await FindMerchantsWithDueMessages(stoppingToken))
                {
                    if (!running.ContainsKey(clientId))
                    {
                        running[clientId] = SendAllDue(clientId, stoppingToken);
                    }
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // E.g. the database is not available for a moment: the messages are safe there and wait for the next round.
                logger.LogError(exception, "Due webhooks could not be read");
            }
        }
    }

    private async Task<List<Guid>> FindMerchantsWithDueMessages(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PspDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        return await db.WebhookMessages
            .Where(m => m.Status == WebhookStatus.Pending && m.NextAttemptAt <= now)
            .Select(m => m.ClientId)
            .Distinct()
            .ToListAsync(ct);
    }

    private async Task SendAllDue(Guid clientId, CancellationToken ct)
    {
        try
        {
            int sent;
            do
            {
                await using var scope = scopes.CreateAsyncScope();
                sent = await scope.ServiceProvider.GetRequiredService<WebhookDelivery>().SendDue(clientId, ct);
            }
            while (sent > 0);
        }
        catch (Exception exception)
        {
            // On shutdown the claimed messages stay in the outbox and are sent again after the claim ends.
            if (!ct.IsCancellationRequested)
            {
                logger.LogError(exception, "Webhooks of client {ClientId} could not be sent", clientId);
            }
        }
    }
}

public static class WebhookExtensions
{
    public static IServiceCollection AddWebhooks(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<WebhookOptions>()
            .Bind(configuration.GetSection(WebhookOptions.SectionName))
            .Validate(o => o.IsValid(), "Webhooks:TimeoutSeconds must be 1 to 30.")
            .ValidateOnStart();
        services.AddScoped<WebhookOutbox>();
        services.AddHostedService<WebhookWorker>();
        services.AddHttpClient<WebhookDelivery>((provider, http) =>
                http.Timeout = TimeSpan.FromSeconds(provider.GetRequiredService<IOptions<WebhookOptions>>().Value.TimeoutSeconds))
            // Messages go only to the registered address, never to where that address might redirect.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
        return services;
    }
}
