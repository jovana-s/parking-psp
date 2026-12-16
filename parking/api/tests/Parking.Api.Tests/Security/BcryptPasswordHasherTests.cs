using Parking.Api.Infrastructure.Security;

namespace Parking.Api.Tests.Security;

public class BcryptPasswordHasherTests
{
    private const string Password = "correct horse battery";

    private readonly BcryptPasswordHasher _hasher = new();

    [Fact]
    public void Hash_does_not_contain_the_password()
    {
        Assert.DoesNotContain(Password, _hasher.Hash(Password));
    }

    [Fact]
    public void Same_password_gets_a_different_hash_every_time()
    {
        Assert.NotEqual(_hasher.Hash(Password), _hasher.Hash(Password));
    }

    [Fact]
    public void Verify_accepts_the_correct_password()
    {
        Assert.True(_hasher.Verify(Password, _hasher.Hash(Password)));
    }

    [Fact]
    public void Verify_rejects_a_wrong_password()
    {
        Assert.False(_hasher.Verify("wrong password", _hasher.Hash(Password)));
    }

    [Fact]
    public void Long_passwords_that_differ_only_after_72_bytes_are_different()
    {
        var prefix = new string('a', 80);

        Assert.False(_hasher.Verify(prefix + "2", _hasher.Hash(prefix + "1")));
    }

    [Theory]
    [InlineData("", "some hash")]
    [InlineData(Password, "")]
    [InlineData(Password, "not a bcrypt hash")]
    public void Verify_returns_false_for_invalid_input(string password, string hash)
    {
        Assert.False(_hasher.Verify(password, hash));
    }
}
