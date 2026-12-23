using System.Security.Cryptography;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Registration;

/// <param name="PspId">The PSP that may open payments for the merchant.</param>
/// <param name="Currency">Currency of the merchant's new account.</param>
public sealed record RegisterMerchantCommand(string MerchantId, string Name, string PspId, string Currency);

/// <summary>What the merchant must receive. It gets no key, because only the PSP talks to the bank.</summary>
public sealed record RegisteredMerchant(string MerchantId, string AccountNumber);

/// <summary>Registers a merchant and opens its account, both in one database transaction.</summary>
public sealed class RegisterMerchantHandler(BankDbContext db, TimeProvider clock)
{
    private static readonly string[] Currencies = ["RSD", "EUR"];

    public async Task<Result<RegisteredMerchant>> Handle(RegisterMerchantCommand command, CancellationToken ct)
    {
        if (Validate(command) is { } invalid)
        {
            return invalid;
        }

        var psp = await db.PspClients.SingleOrDefaultAsync(p => p.PspId == command.PspId, ct);
        if (psp is null)
        {
            return new Error(ErrorType.NotFound, "psp_not_found", $"PSP {command.PspId} does not exist.");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var account = new Account
        {
            Id = Guid.CreateVersion7(now),
            AccountNumber = AccountNumber.Create(RandomNumber()),
            Currency = command.Currency,
            AccountType = AccountType.Merchant,
            CreatedAt = now,
        };
        db.Merchants.Add(new Merchant
        {
            Id = Guid.CreateVersion7(now),
            MerchantId = command.MerchantId,
            Name = command.Name.Trim(),
            Status = MerchantStatus.Active,
            PspClientId = psp.Id,
            Account = account,
            CreatedAt = now,
        });

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException exception) when (exception.IsDuplicateKey("IX_merchants_merchant_id"))
        {
            return new Error(ErrorType.Conflict, "merchant_exists", $"Merchant {command.MerchantId} is already registered.");
        }

        return new RegisteredMerchant(command.MerchantId, account.AccountNumber);
    }

    private static Error? Validate(RegisterMerchantCommand command)
    {
        if (!RegistrationRules.IsValidId(command.MerchantId))
        {
            return new Error(ErrorType.Validation, "invalid_merchant_id",
                "The merchant ID must have 3 to 32 capital letters, digits and hyphens, e.g. BANK-MERCH-001.");
        }

        if (!Currencies.Contains(command.Currency))
        {
            return new Error(ErrorType.Validation, "currency_not_supported", $"The currency must be one of: {string.Join(", ", Currencies)}.");
        }

        return RegistrationRules.CheckName(command.Name);
    }

    // 13 random digits. A repeated number is almost impossible, and the unique index would refuse it.
    private static long RandomNumber() => long.Parse(RandomNumberGenerator.GetString("0123456789", 13));
}
