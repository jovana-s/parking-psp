using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using Bank.Api.Common;
using Bank.Api.Infrastructure.Audit;
using Bank.Domain;

namespace Bank.Api.Infrastructure.Security;

/// <summary>
/// Authenticates a PSP by the HMAC signature of its request. The PSP is known only from the key that
/// signed the request: nothing in the body can claim to be another PSP.
/// </summary>
public sealed class PspSignatureHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    PspSignatureVerifier verifier,
    AuditLog auditLog)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    public const string SchemeName = "PspSignature";

    /// <summary>PSP requests are small. A larger body is rejected before it is read into memory.</summary>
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
            return await Reject("body_too_large", null);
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

        if (check.Psp is not { } psp)
        {
            return await Reject(check.FailureReason!, keyId);
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(PspClaims.PspClientId, psp.PspClientId.ToString()),
                new Claim(PspClaims.PspId, psp.PspId),
                new Claim(PspClaims.KeyId, psp.KeyId),
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    /// <summary>Every rejection gets the same answer, so a caller cannot learn which check failed.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        new Error(ErrorType.Unauthorized, "invalid_signature", "The request signature is missing or not valid.")
            .ToHttpResult()
            .ExecuteAsync(Context);

    private async Task<AuthenticateResult> Reject(string reason, string? keyId)
    {
        // Rejected attempts are recorded (requirement 10 of PCI DSS); the secret and the signature never are.
        // The key ID is only claimed, not proven. Not cancelled when the caller disconnects, which would hide the attempt.
        await auditLog.Add(AuditAction.PspRequestRejected, $"psp-key:{(string.IsNullOrEmpty(keyId) ? "none" : keyId)}",
            $"{Request.Method} {Request.Path}", succeeded: false, reason, CancellationToken.None);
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

    /// <summary>The request target exactly as sent (e.g. still percent-encoded), which is what the PSP signed.</summary>
    private string PathAndQueryAsSent()
    {
        var rawTarget = Context.Features.Get<IHttpRequestFeature>()?.RawTarget;
        return string.IsNullOrEmpty(rawTarget)
            ? $"{Request.PathBase}{Request.Path}{Request.QueryString}"
            : rawTarget;
    }
}

public static class PspClaims
{
    public const string PspClientId = "psp_client_id";
    public const string PspId = "psp_id";
    public const string KeyId = "key_id";

    /// <summary>ID of the PSP that signed the request. Every query of merchants and payments is filtered by it.</summary>
    public static Guid GetPspClientId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirstValue(PspClientId)
            ?? throw new InvalidOperationException("The request is not authenticated by a PSP signature."));
}

public static class PspAuthenticationExtensions
{
    /// <summary>
    /// Every endpoint requires a request signed by a PSP, unless it is explicitly marked with AllowAnonymous
    /// (e.g. /health).
    /// </summary>
    public static IServiceCollection AddPspSignatureAuthentication(this IServiceCollection services)
    {
        services.AddScoped<PspSignatureVerifier>();
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, PspSignatureHandler>(PspSignatureHandler.SchemeName, null);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder(PspSignatureHandler.SchemeName).RequireAuthenticatedUser().Build());

        return services;
    }
}
