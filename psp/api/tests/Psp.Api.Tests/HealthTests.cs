using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Psp.Api.Tests.Persistence;
using Psp.Api.Tests.Security;

namespace Psp.Api.Tests;

/// <summary>
/// Runs the whole application (in the production configuration). The load balancer relies on /health
/// to decide whether an instance can receive traffic, so it must also report a failure correctly.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class HealthTests(DatabaseFixture database)
{
    [Fact]
    public async Task Health_reports_a_working_database()
    {
        await using var factory = CreateFactory(database.ConnectionString);

        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"database\":\"up\"", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Health_reports_an_unavailable_database()
    {
        // Nothing listens on port 1, so the connection is refused immediately.
        await using var factory = CreateFactory("Server=127.0.0.1;Port=1;Database=psp;User=nobody;Password=none;Connection Timeout=2;");

        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Contains("\"database\":\"down\"", await response.Content.ReadAsStringAsync());
    }

    private static WebApplicationFactory<Program> CreateFactory(string connectionString) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", connectionString);
            host.UseSetting("Bank:KeyId", "psp-001-test");
            host.UseSetting("Bank:Secret", TestKeys.BankSecret);
            host.UseSetting("Bank:CallbackSecret", TestKeys.BankCallbackSecret);
            host.UseSetting("SecretEncryption:CurrentKeyId", TestKeys.CurrentKeyId);
            host.UseSetting($"SecretEncryption:Keys:{TestKeys.CurrentKeyId}", TestKeys.MasterKey);
        });
}
