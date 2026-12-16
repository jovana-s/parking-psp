using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Parking.Api.Features.Auth;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Security;
using Parking.Api.Tests.Persistence;

namespace Parking.Api.Tests.Auth;

[Collection(DatabaseCollection.Name)]
public class LoginTests(DatabaseFixture database)
{
    private const string Password = "correct horse battery";

    private readonly BcryptPasswordHasher _hasher = new();

    [Fact]
    public async Task Correct_password_gives_a_token_for_that_user()
    {
        var email = NewEmail();
        await using var db = database.CreateContext();
        var userId = await Register(db, email);

        var result = await CreateHandler(db).Handle(new LoginCommand(email.ToUpperInvariant(), Password), default);

        Assert.True(result.IsSuccess);
        Assert.Equal(userId, result.Value.User.Id);
        Assert.Equal(userId.ToString(), new JsonWebToken(result.Value.Token.Value).Subject);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_give_the_same_error()
    {
        var email = NewEmail();
        await using var db = database.CreateContext();
        await Register(db, email);
        var handler = CreateHandler(db);

        var wrongPassword = await handler.Handle(new LoginCommand(email, "wrong password"), default);
        var unknownEmail = await handler.Handle(new LoginCommand(NewEmail(), Password), default);

        Assert.Equal("invalid_credentials", wrongPassword.Error?.Code);
        Assert.Equal(wrongPassword.Error, unknownEmail.Error);
    }

    private async Task<Guid> Register(ParkingDbContext db, string email)
    {
        var handler = new RegisterHandler(db, _hasher, TimeProvider.System);
        return (await handler.Handle(new RegisterCommand(email, Password, "Ana Test"), default)).Value.Id;
    }

    private LoginHandler CreateHandler(ParkingDbContext db) => new(db, _hasher, new TokenService(
        Options.Create(new JwtOptions
        {
            Issuer = "test-issuer",
            Audience = "test-audience",
            Secret = "test-only-signing-key-0123456789-abcdef",
        }),
        TimeProvider.System));

    private static string NewEmail() => $"{Guid.NewGuid()}@example.com";
}
