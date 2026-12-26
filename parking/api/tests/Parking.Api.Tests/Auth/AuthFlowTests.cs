using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Parking.Api.Features.Auth;
using Parking.Api.Infrastructure.Security;
using Parking.Api.Tests.Persistence;
using Parking.Domain;

namespace Parking.Api.Tests.Auth;

/// <summary>Runs the whole application (in the production configuration) and calls it over HTTP.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class AuthFlowTests(DatabaseFixture database) : IDisposable
{
    private const string Password = "correct horse battery";

    private readonly JwtOptions _jwt = new()
    {
        Issuer = "test-issuer",
        Audience = "test-audience",
        Secret = "test-only-signing-key-0123456789-abcdef",
    };

    private readonly List<IDisposable> _disposables = [];

    [Fact]
    public async Task User_is_logged_in_until_logout()
    {
        var client = CreateClient();
        var email = $"{Guid.NewGuid()}@example.com";

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/current-user")).StatusCode);

        await client.PostAsJsonAsync("/auth/register", new RegisterCommand(email, Password, "Ana Test"));
        var login = await client.PostAsJsonAsync("/auth/login", new LoginCommand(email, Password));
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie);
        Assert.Contains("secure", cookie);
        Assert.Contains("samesite=strict", cookie);

        var currentUser = await client.GetFromJsonAsync<UserResponse>("/auth/current-user");
        Assert.Equal(email, currentUser!.Email);

        await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/current-user")).StatusCode);
    }

    [Fact]
    public async Task Only_a_valid_token_is_accepted()
    {
        var client = CreateClient();
        var command = new RegisterCommand($"{Guid.NewGuid()}@example.com", Password, "Ana Test");
        var response = await client.PostAsJsonAsync("/auth/register", command);
        var registered = await response.Content.ReadFromJsonAsync<RegisterResponse>();
        var user = new User { Id = registered!.Id, Email = command.Email! };

        var twoHoursAgo = new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(-2));
        var otherKey = new JwtOptions { Issuer = _jwt.Issuer, Audience = _jwt.Audience, Secret = "attacker-key-0123456789-0123456789-abc" };

        Assert.Equal(HttpStatusCode.OK, await GetCurrentUser(client, new TokenService(Options.Create(_jwt), TimeProvider.System).Issue(user)));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetCurrentUser(client, new TokenService(Options.Create(_jwt), twoHoursAgo).Issue(user)));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetCurrentUser(client, new TokenService(Options.Create(otherKey), TimeProvider.System).Issue(user)));
    }

    private static async Task<HttpStatusCode> GetCurrentUser(HttpClient client, AccessToken token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/auth/current-user");
        request.Headers.Add("Cookie", $"{AuthCookie.Name}={token.Value}");
        return (await client.SendAsync(request)).StatusCode;
    }

    public void Dispose() => _disposables.ForEach(d => d.Dispose());

    private HttpClient CreateClient()
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            host.UseSetting("Jwt:Issuer", _jwt.Issuer);
            host.UseSetting("Jwt:Audience", _jwt.Audience);
            host.UseSetting("Jwt:Secret", _jwt.Secret);
            host.UseSetting("Psp:KeyId", "test-key");
            host.UseSetting("Psp:Secret", Convert.ToBase64String(new byte[32]));
            host.UseSetting("Psp:WebhookSecret", Convert.ToBase64String(new byte[32]));
            host.ConfigureTestServices(services => services.RemoveStatusWorker());
        });
        _disposables.Add(factory);

        // HTTPS, because the cookie is sent only over a secure connection.
        return factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
    }
}
