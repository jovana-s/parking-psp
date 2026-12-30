using Bank.Api.Infrastructure.ExchangeRates;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.ExchangeRates;

/// <summary>
/// The current rate to RSD. The bank keeps the rates it has read, so it does not call the API for every payment and can still
/// work for a day when the API is down.
/// </summary>
public sealed class CurrentExchangeRate(
    BankDbContext db, ExchangeRateClient client, TimeProvider clock, ILogger<CurrentExchangeRate> logger)
{
    /// <summary>The list changes once a day, so within an hour the saved rate is used without a call.</summary>
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromHours(1);
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    /// <returns>Null when there is no rate from the last 24 hours: a payment is then refused, never calculated with an old rate.</returns>
    public async Task<ExchangeRate?> ToRsd(string currency, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var saved = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.BaseCurrency == currency && r.QuoteCurrency == "RSD")
            .OrderByDescending(r => r.FetchedAt)
            .FirstOrDefaultAsync(ct);
        if (saved is not null && now - saved.FetchedAt < RefreshAfter)
        {
            return saved;
        }

        try
        {
            var rate = new ExchangeRate
            {
                Id = Guid.CreateVersion7(now),
                BaseCurrency = currency,
                QuoteCurrency = "RSD",
                Rate = await client.GetMiddleRateToRsd(currency, ct),
                Source = ExchangeRateClient.Source,
                FetchedAt = now,
            };
            db.ExchangeRates.Add(rate);
            await db.SaveChangesAsync(ct);
            return rate;
        }
        catch (Exception exception) when (exception is not DbUpdateException && !ct.IsCancellationRequested)
        {
            var usable = saved is not null && now - saved.FetchedAt < MaxAge ? saved : null;
            logger.LogWarning(exception, "The {Currency} rate could not be read; the last one is {SavedRate}", currency, usable?.Rate);
            return usable;
        }
    }
}
