using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Parking.Api.Infrastructure.Security;
using Parking.Domain;

namespace Parking.Api.Tests.Security;

public class TokenServiceTests
{
    private const string Secret = "test-only-signing-key-0123456789-abcdef";

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly User _user = new() { Id = Guid.NewGuid(), Email = "driver@example.com" };

    [Fact]
    public void Token_contains_the_user_id_and_email()
    {
        var token = Read(CreateService().Issue(_user).Value);

        Assert.Equal(_user.Id.ToString(), token.Subject);
        Assert.Equal(_user.Email, token.GetClaim(JwtRegisteredClaimNames.Email).Value);
    }

    [Fact]
    public void Token_expires_after_the_configured_time()
    {
        // JWT times have a precision of one second.
        _clock.SetUtcNow(new DateTimeOffset(2100, 1, 1, 12, 0, 0, TimeSpan.Zero));

        var issued = CreateService(expiresMinutes: 45).Issue(_user);

        var expected = new DateTime(2100, 1, 1, 12, 45, 0, DateTimeKind.Utc);
        Assert.Equal(expected, issued.ExpiresAtUtc);
        Assert.Equal(expected, Read(issued.Value).ValidTo);
    }

    [Fact]
    public void Every_token_has_a_different_id()
    {
        var service = CreateService();

        Assert.NotEqual(Read(service.Issue(_user).Value).Id, Read(service.Issue(_user).Value).Id);
    }

    [Fact]
    public async Task Valid_token_is_accepted()
    {
        Assert.True((await Validate(CreateService().Issue(_user).Value)).IsValid);
    }

    [Fact]
    public async Task Token_signed_with_another_key_is_rejected()
    {
        var result = await Validate(CreateService().Issue(_user).Value, "another-signing-key-0123456789-abcdefgh");

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Token_with_changed_content_is_rejected()
    {
        var service = CreateService();
        var original = service.Issue(_user).Value.Split('.');
        var other = service.Issue(new User { Id = Guid.NewGuid(), Email = "other@example.com" }).Value.Split('.');

        // The content of one token with the signature of another one.
        var result = await Validate($"{original[0]}.{other[1]}.{original[2]}");

        Assert.False(result.IsValid);
    }

    [Fact]
    public async Task Expired_token_is_rejected()
    {
        var twoHoursAgo = new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(-2));

        var result = await Validate(CreateService(expiresMinutes: 60, twoHoursAgo).Issue(_user).Value);

        Assert.IsType<SecurityTokenExpiredException>(result.Exception);
    }

    private TokenService CreateService(int expiresMinutes = 60, TimeProvider? clock = null) => new(
        Options.Create(new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            Secret = Secret,
            ExpiresMinutes = expiresMinutes,
        }),
        clock ?? _clock);

    private static JsonWebToken Read(string token) => new(token);

    private static Task<TokenValidationResult> Validate(string token, string secret = Secret) =>
        new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = "test-issuer",
            ValidAudience = "test-audience",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
        });
}
