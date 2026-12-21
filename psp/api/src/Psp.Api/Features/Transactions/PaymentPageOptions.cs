namespace Psp.Api.Features.Transactions;

/// <summary>Where the customer pays. The page itself comes in step 7; the merchant already gets its address.</summary>
public sealed class PaymentPageOptions
{
    public const string SectionName = "PaymentPage";

    /// <summary>Public address of the PSP as the customer's browser sees it, e.g. http://localhost:5102.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    public string UrlFor(string paymentToken) => $"{BaseUrl.TrimEnd('/')}/pay/{paymentToken}";

    internal bool IsValid() =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}
