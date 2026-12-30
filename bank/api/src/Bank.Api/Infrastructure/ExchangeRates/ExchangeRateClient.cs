using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Bank.Api.Infrastructure.ExchangeRates;

public sealed class ExchangeRateOptions
{
    public const string SectionName = "ExchangeRates";

    /// <summary>Address of the API, with "/" at the end.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    /// <summary>Short, because the customer waits for the payment page during the call.</summary>
    public int TimeoutSeconds { get; set; } = 3;

    internal bool IsValid() =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && BaseUrl.EndsWith('/')
        && TimeoutSeconds is >= 1 and <= 5;
}

/// <summary>
/// Reads the exchange rate list of the National Bank of Serbia through a public API (https://kurs.resenje.org/doc). On weekends and
/// holidays it returns the last published list.
/// </summary>
public sealed class ExchangeRateClient(HttpClient http)
{
    public const string Source = "NBS middle rate (kurs.resenje.org)";

    /// <summary>The middle rate: how many RSD one unit of the currency is worth. Throws when there is no usable answer.</summary>
    public async Task<decimal> GetMiddleRateToRsd(string currency, CancellationToken ct)
    {
        var answer = await http.GetFromJsonAsync<RateAnswer>($"api/v1/currencies/{currency.ToLowerInvariant()}/rates/today", ct);
        if (answer is not { Middle: > 0, Parity: > 0 } || !string.Equals(answer.Code, currency, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"The exchange rate API returned no rate for {currency}.");
        }

        // Some currencies are listed per 100 units.
        return answer.Middle / answer.Parity;
    }

    private sealed record RateAnswer(
        [property: JsonPropertyName("code")] string? Code,
        [property: JsonPropertyName("parity")] int Parity,
        [property: JsonPropertyName("exchange_middle")] decimal Middle);
}

public static class ExchangeRateClientExtensions
{
    public static IServiceCollection AddExchangeRateClient(this IServiceCollection services, IConfiguration configuration)
    {
        services
            .AddOptions<ExchangeRateOptions>()
            .Bind(configuration.GetSection(ExchangeRateOptions.SectionName))
            .Validate(o => o.IsValid(), "ExchangeRates:BaseUrl must be an http or https address ending with '/', and TimeoutSeconds 1 to 5.")
            .ValidateOnStart();
        services.AddHttpClient<ExchangeRateClient>((provider, http) =>
        {
            var options = provider.GetRequiredService<IOptions<ExchangeRateOptions>>().Value;
            http.BaseAddress = new Uri(options.BaseUrl);
            http.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
        return services;
    }
}
