using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Psp.Api.Common;
using Psp.Plugins.Abstractions;

namespace Psp.Api.Infrastructure.Security;

/// <summary>
/// Authenticates a merchant by the HMAC signature of its request. The merchant is known only from the key that
/// signed the request: nothing in the body can claim to be another merchant.
/// </summary>
public sealed class MerchantSignatureHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    MerchantSignatureVerifier verifier)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    public const string SchemeName = "MerchantSignature";

    /// <summary>Merchant requests are small. A larger body is rejected before it is read into memory.</summary>
    public const int MaxBodyBytes = 64 * 1024;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // ASP.NET Core authenticates before it looks at AllowAnonymous, so public endpoints get here too. Nobody signs those
        // requests. Without this, every visit to a payment page would be logged as a rejected request, together with the
        // token in its address.
        if (Context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null)
        {
            return AuthenticateResult.NoResult();
        }

        var body = await ReadBody();
        if (body is null)
        {
            return Reject("body_too_large", null);
        }

        var keyId = Request.Headers[RequestSignature.KeyIdHeader].ToString();
        var check = await verifier.Verify(
            Request.Method,
            PathAndQueryAsSent(),
            keyId,
            Request.Headers[RequestSignature.TimestampHeader].ToString(),
            Request.Headers[RequestSignature.SignatureHeader].ToString(),
            body,
            Context.RequestAborted);

        if (check.Merchant is not { } merchant)
        {
            return Reject(check.FailureReason!, keyId);
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(MerchantClaims.ClientId, merchant.ClientId.ToString()),
                new Claim(MerchantClaims.MerchantId, merchant.MerchantId),
                new Claim(MerchantClaims.KeyId, merchant.KeyId),
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    /// <summary>Every rejection gets the same answer, so a caller cannot learn which check failed.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        new Error(ErrorType.Unauthorized, "invalid_signature", "The request signature is missing or not valid.")
            .ToHttpResult()
            .ExecuteAsync(Context);

    private AuthenticateResult Reject(string reason, string? keyId)
    {
        // Rejected attempts are recorded (requirement 10 of PCI DSS); the secret and the signature never are.
        Logger.LogWarning("Rejected signed request {Method} {Path}: {Reason} (key {KeyId})",
            Request.Method, Request.Path, reason, string.IsNullOrEmpty(keyId) ? "-" : keyId);
        return AuthenticateResult.Fail(reason);
    }

    /// <summary>
    /// Reads the exact bytes of the body, because the signature covers them, and rewinds the stream so the
    /// endpoint can read the body again.
    /// </summary>
    private async Task<byte[]?> ReadBody()
    {
        if (Request.ContentLength > MaxBodyBytes)
        {
            return null;
        }

        Request.EnableBuffering(bufferThreshold: MaxBodyBytes, bufferLimit: MaxBodyBytes);
        using var buffer = new MemoryStream();
        try
        {
            await Request.Body.CopyToAsync(buffer, Context.RequestAborted);
        }
        catch (IOException)
        {
            // The buffer limit was exceeded (a body without Content-Length).
            return null;
        }
        finally
        {
            Request.Body.Position = 0;
        }

        return buffer.ToArray();
    }

    /// <summary>The request target exactly as sent (e.g. still percent-encoded), which is what the merchant signed.</summary>
    private string PathAndQueryAsSent()
    {
        var rawTarget = Context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        return string.IsNullOrEmpty(rawTarget)
            ? $"{Request.PathBase}{Request.Path}{Request.QueryString}"
            : rawTarget;
    }
}

public static class MerchantClaims
{
    public const string ClientId = "client_id";
    public const string MerchantId = "merchant_id";
    public const string KeyId = "key_id";

    /// <summary>ID of the merchant that signed the request. Every query of merchant data is filtered by it.</summary>
    public static Guid GetClientId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirstValue(ClientId)
            ?? throw new InvalidOperationException("The request is not authenticated by a merchant signature."));
}

public static class MerchantAuthenticationExtensions
{
    /// <summary>
    /// Every endpoint requires a request signed by a merchant, unless it is explicitly marked with AllowAnonymous
    /// (e.g. /health) or later given another scheme (e.g. the bank's callback).
    /// </summary>
    public static IServiceCollection AddMerchantSignatureAuthentication(this IServiceCollection services)
    {
        services.AddScoped<MerchantSignatureVerifier>();
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, MerchantSignatureHandler>(MerchantSignatureHandler.SchemeName, null);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder(MerchantSignatureHandler.SchemeName).RequireAuthenticatedUser().Build());

        return services;
    }
}
