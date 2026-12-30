using System.Security.Claims;
using System.Text;
using Bank.Domain;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Bank.Api.Infrastructure.Security;

/// <summary>A signed access token and the moment it stops being valid (UTC).</summary>
public sealed record AccessToken(string Value, DateTime ExpiresAt);

/// <summary>Issues HS256-signed JWT access tokens with the claims sub (customer ID) and jti (unique token ID).</summary>
public sealed class CustomerTokens(IOptions<JwtOptions> options, TimeProvider clock)
{
    private readonly JsonWebTokenHandler _handler = new();

    public AccessToken Issue(Customer customer)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(options.Value.ExpiresMinutes);

        return new AccessToken(_handler.CreateToken(new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, customer.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            ]),
            Issuer = options.Value.Issuer,
            Audience = options.Value.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = expires,
            SigningCredentials = new SigningCredentials(CustomerAuthentication.SigningKey(options.Value), SecurityAlgorithms.HmacSha256),
        }), expires);
    }
}

public static class CustomerAuthentication
{
    /// <summary>
    /// Endpoints of the mobile app require this policy. A token does not open the endpoints for PSPs, and a PSP's signature does
    /// not open these.
    /// </summary>
    public const string Policy = "Customer";

    public static IServiceCollection AddCustomerAuthentication(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<CustomerPasswordHasher>();
        services.AddSingleton<CustomerTokens>();

        // The app sends the token in the Authorization header. It is not a browser, so there is no cookie and no CSRF.
        services.AddAuthentication().AddJwtBearer();
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((bearer, jwt) =>
            {
                // Keep the original claim names ("sub" stays "sub").
                bearer.MapInboundClaims = false;
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Value.Issuer,
                    ValidAudience = jwt.Value.Audience,
                    IssuerSigningKey = SigningKey(jwt.Value),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    // The default tolerance of 5 minutes would extend the life of a token.
                    ClockSkew = TimeSpan.Zero,
                };
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Policy, new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme).RequireAuthenticatedUser().Build());

        return services;
    }

    /// <summary>ID of the signed-in customer. The paying account is found by it, never by anything the app sends.</summary>
    public static Guid GetCustomerId(this ClaimsPrincipal principal) =>
        Guid.Parse(principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? throw new InvalidOperationException("The token has no customer ID."));

    internal static SymmetricSecurityKey SigningKey(JwtOptions options) => new(Encoding.UTF8.GetBytes(options.Secret));
}
