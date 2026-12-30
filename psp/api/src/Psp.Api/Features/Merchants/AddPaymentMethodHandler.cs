using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;

namespace Psp.Api.Features.Merchants;

public sealed record AddPaymentMethodCommand(string MerchantId, PaymentMethodSubscription PaymentMethod);

/// <summary>
/// Subscribes a registered merchant to one more payment method. Customers see it on the next payment page they open: neither the
/// PSP nor the merchant has to be stopped or changed.
/// </summary>
public sealed class AddPaymentMethodHandler(PspDbContext db, SecretProtector protector, TimeProvider clock)
{
    /// <returns>The code of the added method.</returns>
    public async Task<Result<string>> Handle(AddPaymentMethodCommand command, CancellationToken ct)
    {
        var (code, config) = command.PaymentMethod;
        if (PaymentMethodSubscriptions.Check(command.PaymentMethod) is { } invalid)
        {
            return invalid;
        }

        var client = await db.Clients.AsNoTracking().SingleOrDefaultAsync(c => c.MerchantId == command.MerchantId, ct);
        if (client is null)
        {
            return new Error(ErrorType.NotFound, "merchant_not_found", $"Merchant {command.MerchantId} does not exist.");
        }

        var method = await db.PaymentMethods.AsNoTracking().SingleOrDefaultAsync(m => m.Code == code && m.Enabled, ct);
        if (method is null)
        {
            return new Error(ErrorType.Validation, "unknown_payment_method", $"{code} is not one of the enabled payment methods.");
        }

        if (await db.ClientPaymentMethods.AnyAsync(m => m.ClientId == client.Id && m.PaymentMethodId == method.Id, ct))
        {
            return new Error(ErrorType.Conflict, "already_subscribed", $"Merchant {command.MerchantId} already has {code}.");
        }

        db.ClientPaymentMethods.Add(PaymentMethodSubscriptions.Create(client.Id, method.Id, config, protector, clock.GetUtcNow().UtcDateTime));
        await db.SaveChangesAsync(ct);
        return code;
    }
}
