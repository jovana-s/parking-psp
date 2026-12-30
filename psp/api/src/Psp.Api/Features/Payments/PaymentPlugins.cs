using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Features.Payments;

/// <summary>Finds the plug-in of a transaction whose payment method is already chosen, and what the plug-in has to know about it.</summary>
public sealed class PaymentPlugins(PspDbContext db, IEnumerable<IPaymentMethodPlugin> plugins, SecretProtector protector)
{
    public async Task<(IPaymentMethodPlugin Plugin, PaymentContext Context)> Find(Transaction transaction, CancellationToken ct)
    {
        // Also when the merchant has switched the method off in the meantime: a payment that was started must be finished.
        var method = await db.ClientPaymentMethods.AsNoTracking()
            .Where(m => m.ClientId == transaction.ClientId && m.PaymentMethodId == transaction.PaymentMethodId)
            .Select(m => new { m.PaymentMethodId, m.PaymentMethod.Code, m.ConfigEncrypted })
            .SingleAsync(ct);
        var settings = protector.Unprotect(
            method.ConfigEncrypted, SecretPurposes.PaymentMethodConfig(transaction.ClientId, method.PaymentMethodId));

        return (plugins.Single(p => p.Code == method.Code),
            new PaymentContext(transaction.Id, transaction.Amount, transaction.Currency, transaction.ExpiresAt, settings));
    }
}
