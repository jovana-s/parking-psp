using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Registration;

public sealed record RegisterPspCommand(string PspId, string Name, string CallbackUrl, string ReturnUrl);

/// <summary>Everything the PSP must receive. The secrets are shown only once.</summary>
/// <param name="Key">The PSP signs its requests to the bank with it.</param>
/// <param name="CallbackSecret">The bank signs payment outcomes with it, and the PSP verifies them.</param>
public sealed record RegisteredPsp(string PspId, IssuedPspKey Key, string CallbackSecret);

/// <summary>Registers a PSP: its addresses, its first key and its callback secret, all in one database transaction.</summary>
public sealed class RegisterPspHandler(BankDbContext db, SecretProtector protector, TimeProvider clock)
{
    public async Task<Result<RegisteredPsp>> Handle(RegisterPspCommand command, CancellationToken ct)
    {
        if (Validate(command) is { } invalid)
        {
            return invalid;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var id = Guid.CreateVersion7(now);
        var callbackSecret = PspKeys.NewSecret();
        var (key, issued) = PspKeys.Create(id, command.PspId, protector, now);

        db.PspClients.Add(new PspClient
        {
            Id = id,
            PspId = command.PspId,
            Name = command.Name.Trim(),
            Status = PspStatus.Active,
            CallbackUrl = command.CallbackUrl,
            ReturnUrl = command.ReturnUrl,
            CallbackSecretEncrypted = protector.Protect(callbackSecret, SecretPurposes.CallbackSecret(id)),
            CreatedAt = now,
            Keys = [key],
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_psp_clients_psp_id"))
        {
            return new Error(ErrorType.Conflict, "psp_exists", $"PSP {command.PspId} is already registered.");
        }

        return new RegisteredPsp(command.PspId, issued, callbackSecret);
    }

    private static Error? Validate(RegisterPspCommand command)
    {
        if (!RegistrationRules.IsValidId(command.PspId))
        {
            return new Error(ErrorType.Validation, "invalid_psp_id",
                "The PSP ID must have 3 to 32 capital letters, digits and hyphens, e.g. PSP-001.");
        }

        return RegistrationRules.CheckName(command.Name)
            ?? RegistrationRules.CheckUrl(command.CallbackUrl)
            ?? RegistrationRules.CheckUrl(command.ReturnUrl);
    }
}
