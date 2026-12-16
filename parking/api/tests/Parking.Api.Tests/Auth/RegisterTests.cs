using Microsoft.EntityFrameworkCore;
using Parking.Api.Features.Auth;
using Parking.Api.Infrastructure.Persistence;
using Parking.Api.Infrastructure.Security;
using Parking.Api.Tests.Persistence;

namespace Parking.Api.Tests.Auth;

[Collection(DatabaseCollection.Name)]
public class RegisterTests(DatabaseFixture database)
{
    private const string Password = "correct horse battery";

    private readonly BcryptPasswordHasher _hasher = new();

    [Fact]
    public async Task Creates_a_user_with_a_hashed_password_and_default_notification_settings()
    {
        var email = NewEmail();
        await using var db = database.CreateContext();

        var result = await CreateHandler(db).Handle(new RegisterCommand($" {email.ToUpperInvariant()} ", Password, "Ana Test"), default);

        Assert.True(result.IsSuccess);
        await using var fresh = database.CreateContext();
        var user = await fresh.Users.Include(u => u.NotificationSetting).SingleAsync(u => u.Id == result.Value.Id);
        Assert.Equal(email, user.Email);
        Assert.True(_hasher.Verify(Password, user.PasswordHash));
        Assert.Equal(5, user.NotificationSetting!.MinutesBefore);
    }

    [Fact]
    public async Task Email_can_be_registered_only_once_even_by_simultaneous_requests()
    {
        var command = new RegisterCommand(NewEmail(), Password, "Ana Test");
        await using var db1 = database.CreateContext();
        await using var db2 = database.CreateContext();

        var results = await Task.WhenAll(
            Task.Run(() => CreateHandler(db1).Handle(command, default)),
            Task.Run(() => CreateHandler(db2).Handle(command, default)));

        Assert.Single(results, r => r.IsSuccess);
        Assert.Single(results, r => r.Error?.Code == "email_taken");
    }

    [Theory]
    [InlineData("not an email", Password, "Ana Test", "email_invalid")]
    [InlineData("ana@example", Password, "Ana Test", "email_invalid")]
    [InlineData("ana@example.com", "short", "Ana Test", "password_length")]
    [InlineData("ana@example.com", Password, " ", "full_name_invalid")]
    [InlineData(null, null, null, "email_invalid")]
    public async Task Invalid_data_is_rejected(string? email, string? password, string? fullName, string expectedCode)
    {
        await using var db = database.CreateContext();

        var result = await CreateHandler(db).Handle(new RegisterCommand(email, password, fullName), default);

        Assert.Equal(expectedCode, result.Error?.Code);
    }

    private RegisterHandler CreateHandler(ParkingDbContext db) => new(db, _hasher, TimeProvider.System);

    private static string NewEmail() => $"{Guid.NewGuid()}@example.com";
}
