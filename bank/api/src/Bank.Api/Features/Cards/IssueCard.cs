using System.Security.Cryptography;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Infrastructure.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Features.Cards;

/// <param name="Brand">VISA, MASTERCARD or DINA.</param>
/// <param name="Expiry">MM/YY.</param>
public sealed record IssueCardCommand(string AccountNumber, string HolderName, string Brand, string Expiry);

/// <summary>What is printed on the card. The number and the CVV are shown only here, once.</summary>
public sealed record IssuedCard(string Pan, string HolderName, string Expiry, string Cvv)
{
    /// <summary>Keeps the card data out of logs, whoever writes the whole record there.</summary>
    public override string ToString() => $"IssuedCard ****{Pan[^4..]}";
}

/// <summary>Issues a card for a customer's account.</summary>
public sealed class IssueCardHandler(BankDbContext db, SecretProtector protector, CardSecurity cardSecurity, TimeProvider clock)
{
    private const int MaxHolderNameLength = 100;

    public async Task<Result<IssuedCard>> Handle(IssueCardCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var holderName = command.HolderName.Trim().ToUpperInvariant();
        if (holderName.Length is 0 or > MaxHolderNameLength)
        {
            return new Error(ErrorType.Validation, "invalid_holder_name", $"The holder's name must have 1 to {MaxHolderNameLength} characters.");
        }

        if (ParseBrand(command.Brand) is not { } brand)
        {
            return new Error(ErrorType.Validation, "invalid_brand", "The brand must be VISA, MASTERCARD or DINA.");
        }

        if (!CardExpiry.TryParse(command.Expiry, out var expiry) || expiry.IsPast(now))
        {
            return new Error(ErrorType.Validation, "invalid_expiry", "The expiry date must be written as MM/YY and must not be in the past.");
        }

        var accountId = await db.Accounts
            .Where(a => a.AccountNumber == command.AccountNumber && a.AccountType == AccountType.Customer)
            .Select(a => (Guid?)a.Id)
            .SingleOrDefaultAsync(ct);
        if (accountId is null)
        {
            return new Error(ErrorType.NotFound, "account_not_found", "There is no customer account with that number.");
        }

        var id = Guid.CreateVersion7(now);
        var pan = CardNumber.Create(brand, RandomNumberGenerator.GetString("0123456789", 9));
        db.Cards.Add(new Card
        {
            Id = id,
            AccountId = accountId.Value,
            PanEncrypted = protector.Protect(pan, SecretPurposes.CardPan(id)),
            PanHash = cardSecurity.HashPan(pan),
            Last4 = pan[^4..],
            HolderName = holderName,
            ExpiryMonth = expiry.Month,
            ExpiryYear = expiry.Year,
            Brand = brand,
            Status = CardStatus.Active,
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);

        return new IssuedCard(pan, holderName, expiry.ToString(), cardSecurity.ComputeCvv(pan, expiry));
    }

    private static CardBrand? ParseBrand(string text) => text switch
    {
        "VISA" => CardBrand.Visa,
        "MASTERCARD" => CardBrand.Mastercard,
        "DINA" => CardBrand.Dina,
        _ => null,
    };
}
