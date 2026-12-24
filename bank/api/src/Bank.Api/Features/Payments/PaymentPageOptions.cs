namespace Bank.Api.Features.Payments;

/// <summary>Where the customer enters the card data or scans the QR code.</summary>
public sealed class PaymentPageOptions
{
    public const string SectionName = "PaymentPage";

    /// <summary>Public address of the bank as the customer's browser sees it, e.g. http://localhost:5103.</summary>
    public string BaseUrl { get; set; } = string.Empty;

    public string UrlFor(string paymentId) => $"{BaseUrl.TrimEnd('/')}/pay/{paymentId}";

    internal bool IsValid() =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https";
}
