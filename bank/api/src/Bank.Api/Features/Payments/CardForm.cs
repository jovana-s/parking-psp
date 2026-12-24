using Bank.Domain;

namespace Bank.Api.Features.Payments;

/// <summary>The card data as the customer typed it.</summary>
public sealed record CardForm(string? Pan, string? HolderName, string? Expiry, string? Cvv)
{
    private const int CvvLength = 3;
    private const int MaxHolderNameLength = 100;

    /// <summary>
    /// Checks only the format, without the database: a typing mistake sends the customer back to the form and does not
    /// use up the only attempt.
    /// </summary>
    /// <param name="card">The card data without spaces; null if any field is wrong.</param>
    /// <returns>The names of the wrong fields.</returns>
    public IReadOnlySet<string> Validate(DateTime now, out CardDetails? card)
    {
        // The number is often typed in groups of four, as it is printed on the card.
        var pan = (Pan ?? "").Replace(" ", "");
        var holderName = (HolderName ?? "").Trim();
        var cvv = (Cvv ?? "").Trim();
        var wrong = new HashSet<string>();

        if (!CardNumber.IsValid(pan))
        {
            wrong.Add(nameof(Pan));
        }

        if (holderName.Length is < 2 or > MaxHolderNameLength || holderName.Any(c => char.IsDigit(c) || char.IsControl(c)))
        {
            wrong.Add(nameof(HolderName));
        }

        if (!CardExpiry.TryParse(Expiry?.Trim(), out var expiry) || expiry.IsPast(now))
        {
            wrong.Add(nameof(Expiry));
        }

        if (cvv.Length != CvvLength || !cvv.All(char.IsAsciiDigit))
        {
            wrong.Add(nameof(Cvv));
        }

        card = wrong.Count == 0 ? new CardDetails(pan, holderName, expiry, cvv) : null;
        return wrong;
    }

    /// <summary>Keeps the card data out of logs, whoever writes the whole record there.</summary>
    public override string ToString() => nameof(CardForm);
}

/// <summary>Correctly written card data. It says nothing about whether the card exists.</summary>
public sealed record CardDetails(string Pan, string HolderName, CardExpiry Expiry, string Cvv)
{
    /// <summary>Keeps the card data out of logs, whoever writes the whole record there.</summary>
    public override string ToString() => $"CardDetails ****{Pan[^4..]}";
}
