using Microsoft.EntityFrameworkCore;
using Psp.Api.Common;
using Psp.Api.Infrastructure.Persistence;
using Psp.Api.Infrastructure.Security;
using Psp.Domain;

namespace Psp.Api.Features.Merchants;

public sealed record IssueApiKeyCommand(string MerchantId);

/// <summary>
/// Issues an additional key to a merchant, for a rotation: both keys work until the merchant switches to the
/// new one and the old one is revoked.
/// </summary>
public sealed class IssueApiKeyHandler(PspDbContext db, SecretProtector protector, TimeProvider clock)
{
    public async Task<Result<IssuedApiKey>> Handle(IssueApiKeyCommand command, CancellationToken ct)
    {
        var client = await db.Clients.SingleOrDefaultAsync(c => c.MerchantId == command.MerchantId, ct);
        if (client is null)
        {
            return new Error(ErrorType.NotFound, "merchant_not_found", $"Merchant {command.MerchantId} does not exist.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var activeKeys = await db.ClientApiKeys.CountAsync(
            k => k.ClientId == client.Id && k.Status == ApiKeyStatus.Active && (k.ExpiresAt == null || k.ExpiresAt > now), ct);
        if (activeKeys >= ApiKeys.MaxActivePerMerchant)
        {
            return new Error(ErrorType.Conflict, "too_many_active_keys",
                $"The merchant already has {ApiKeys.MaxActivePerMerchant} active keys. Revoke the old one first.");
        }

        var (key, issued) = ApiKeys.Create(client.Id, client.MerchantId, protector, now);
        db.ClientApiKeys.Add(key);
        await db.SaveChangesAsync(ct);

        return issued;
    }
}
