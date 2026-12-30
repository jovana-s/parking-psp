namespace Bank.Domain;

/// <summary>A rate the bank got from the exchange rate list. Kept for good, because it shows how an amount in RSD was calculated.</summary>
public class ExchangeRate
{
    public Guid Id { get; set; }
    public string BaseCurrency { get; set; } = string.Empty;
    public string QuoteCurrency { get; set; } = string.Empty;
    /// <summary>How much of the quote currency one unit of the base currency is worth.</summary>
    public decimal Rate { get; set; }
    public string Source { get; set; } = string.Empty;
    public DateTime FetchedAt { get; set; }

    public decimal Convert(decimal amount) => decimal.Round(amount * Rate, 2, MidpointRounding.AwayFromZero);
}
