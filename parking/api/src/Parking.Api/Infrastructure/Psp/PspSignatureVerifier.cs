using System.Globalization;
using Microsoft.Extensions.Options;

namespace Parking.Api.Infrastructure.Psp;

/// <summary>Checks that a request was signed by the PSP with the webhook secret, following the contract's verification steps.</summary>
public sealed class PspSignatureVerifier(IOptions<PspOptions> options, TimeProvider clock)
{
    /// <summary>Limits how long a captured request could be sent again.</summary>
    private static readonly TimeSpan AllowedClockDifference = TimeSpan.FromMinutes(5);

    /// <param name="body">The exact bytes that arrived, because the signature covers them.</param>
    public bool IsValid(HttpRequest request, byte[] body)
    {
        var timestamp = request.Headers[RequestSigner.TimestampHeader].ToString();
        var isRecent = long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            && Math.Abs(clock.GetUtcNow().ToUnixTimeSeconds() - seconds) <= AllowedClockDifference.TotalSeconds;

        return isRecent && RequestSigner.Matches(
            Convert.FromBase64String(options.Value.WebhookSecret),
            RequestSigner.CanonicalString(request.Method, $"{request.PathBase}{request.Path}{request.QueryString}", timestamp, body),
            request.Headers[RequestSigner.SignatureHeader].ToString());
    }
}
