using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Registration;

public sealed record IssuePspKeyCommand(string PspId);

/// <summary>
/// Issues an additional key to a PSP, for a rotation: both keys work until the PSP switches to the
/// new one and the old one is revoked.
/// </summary>
public sealed class IssuePspKeyHandler(BankDbContext db, SecretProtector protector, TimeProvider clock)
{
    public async Task<Result<IssuedPspKey>> Handle(IssuePspKeyCommand command, CancellationToken ct)
    {
        var psp = await db.PspClients.SingleOrDefaultAsync(p => p.PspId == command.PspId, ct);
        if (psp is null)
        {
            return new Error(ErrorType.NotFound, "psp_not_found", $"PSP {command.PspId} does not exist.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var activeKeys = await db.PspClientKeys.CountAsync(
            k => k.PspClientId == psp.Id && k.Status == PspKeyStatus.Active && (k.ExpiresAt == null || k.ExpiresAt > now), ct);
        if (activeKeys >= PspKeys.MaxActivePerPsp)
        {
            return new Error(ErrorType.Conflict, "too_many_active_keys",
                $"The PSP already has {PspKeys.MaxActivePerPsp} active keys. Revoke the old one first.");
        }

        var (key, issued) = PspKeys.Create(psp.Id, psp.PspId, protector, now);
        db.PspClientKeys.Add(key);
        await db.SaveChangesAsync(ct);

        return issued;
    }
}
