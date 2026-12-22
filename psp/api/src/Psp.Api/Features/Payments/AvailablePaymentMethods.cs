using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Payments;

/// <param name="ConfigEncrypted">The plug-in's settings for the merchant, still encrypted.</param>
public sealed record AvailablePaymentMethod(
    Guid Id, string Code, string DisplayName, string ConfigEncrypted, IPaymentMethodPlugin Plugin);

/// <summary>
/// The one rule about which methods a customer can use: the merchant is subscribed, the method is switched on for the
/// merchant and in the whole PSP, and an installed plug-in handles it and accepts the currency.
/// </summary>
public sealed class AvailablePaymentMethods(PspDbContext db, IEnumerable<IPaymentMethodPlugin> plugins)
{
    public async Task<IReadOnlyList<AvailablePaymentMethod>> For(Guid clientId, string currency, CancellationToken ct)
    {
        var usable = plugins.Where(p => p.Supports(currency)).ToDictionary(p => p.Code);

        var subscribed = await db.ClientPaymentMethods
            .AsNoTracking()
            .Where(m => m.ClientId == clientId && m.Active && m.PaymentMethod.Enabled)
            .OrderBy(m => m.PaymentMethod.Code)
            .Select(m => new { m.PaymentMethod.Id, m.PaymentMethod.Code, m.PaymentMethod.DisplayName, m.ConfigEncrypted })
            .ToListAsync(ct);

        return subscribed
            .Where(m => usable.ContainsKey(m.Code))
            .Select(m => new AvailablePaymentMethod(m.Id, m.Code, m.DisplayName, m.ConfigEncrypted, usable[m.Code]))
            .ToList();
    }
}
