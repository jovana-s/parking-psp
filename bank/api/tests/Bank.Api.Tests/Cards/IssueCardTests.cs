using Bank.Api.Common;
using Bank.Api.Features.Accounts;
using Bank.Api.Features.Cards;
using Bank.Api.Infrastructure.Security;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Time.Testing;

namespace Bank.Api.Tests.Cards;

[Collection(DatabaseCollection.Name)]
public sealed class IssueCardTests(DatabaseFixture database)
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
    private readonly SecretProtector _protector = TestKeys.Protector();
    private readonly CardSecurity _cardSecurity = TestKeys.CardSecurity();

    [Fact]
    public async Task The_database_never_contains_a_readable_card_number_or_the_cvv()
    {
        var issued = (await Issue(await OpenAccount())).Value;

        await using var db = database.CreateContext();
        // Found by the number, without decrypting any card.
        var hash = _cardSecurity.HashPan(issued.Pan);
        var card = await db.Cards.SingleAsync(c => c.PanHash == hash);

        Assert.True(CardNumber.IsValid(issued.Pan));
        Assert.Equal((issued.Pan[^4..], "ANA ANIC", 12, 2029, CardBrand.Visa), (card.Last4, card.HolderName, card.ExpiryMonth, card.ExpiryYear, card.Brand));
        Assert.Equal(issued.Pan, _protector.Unprotect(card.PanEncrypted, SecretPurposes.CardPan(card.Id)));
        Assert.DoesNotContain(issued.Pan, card.PanEncrypted);
        Assert.DoesNotContain(db.Model.FindEntityType(typeof(Card))!.GetProperties(), p => p.Name.Contains("Cvv", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(issued.Pan, issued.ToString());
    }

    [Fact]
    public async Task The_cvv_is_correct_only_for_its_own_card_and_expiry_date()
    {
        var issued = (await Issue(await OpenAccount())).Value;
        Assert.True(CardExpiry.TryParse(issued.Expiry, out var expiry));

        Assert.True(_cardSecurity.IsCvvCorrect(issued.Pan, expiry, issued.Cvv));
        Assert.False(_cardSecurity.IsCvvCorrect(issued.Pan, expiry, issued.Cvv == "123" ? "124" : "123"));
        Assert.False(_cardSecurity.IsCvvCorrect(issued.Pan, expiry, ""));
        // Three digits can match by chance, so several other dates are tried.
        Assert.Contains(Enumerable.Range(1, 11), month => !_cardSecurity.IsCvvCorrect(issued.Pan, new CardExpiry(month, 2029), issued.Cvv));
    }

    [Fact]
    public async Task Invalid_cards_are_not_issued()
    {
        var account = await OpenAccount();

        Assert.Equal("invalid_expiry", (await Issue(account, expiry: "11/26")).Error?.Code);
        Assert.Equal("invalid_brand", (await Issue(account, brand: "AMEX")).Error?.Code);
        Assert.Equal("account_not_found", (await Issue(AccountNumber.Create(1))).Error?.Code);
    }

    private async Task<string> OpenAccount()
    {
        await using var db = database.CreateContext();
        return (await new OpenAccountHandler(db, _clock).Handle(new OpenAccountCommand("RSD", 10_000m), CancellationToken.None)).Value.AccountNumber;
    }

    private async Task<Result<IssuedCard>> Issue(string accountNumber, string brand = "VISA", string expiry = "12/29")
    {
        await using var db = database.CreateContext();
        return await new IssueCardHandler(db, _protector, _cardSecurity, _clock).Handle(
            new IssueCardCommand(accountNumber, "Ana Anic", brand, expiry), CancellationToken.None);
    }
}
