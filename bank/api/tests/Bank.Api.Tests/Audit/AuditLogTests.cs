using System.Net;
using System.Net.Http.Json;
using Bank.Api.Features;
using Bank.Api.Infrastructure.Audit;
using Bank.Api.Infrastructure.Persistence;
using Bank.Api.Tests.Persistence;
using Bank.Api.Tests.Security;
using Bank.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bank.Api.Tests.Audit;

/// <summary>The whole application runs. The log is one for all the tests in the collection, like in the real bank.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class AuditLogTests(DatabaseFixture database) : IAsyncLifetime
{
    private WebApplicationFactory<Program> _factory = null!;
    private long _lastBefore;

    public async Task InitializeAsync()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
        {
            host.UseEnvironment("Production");
            host.UseSetting("ConnectionStrings:Default", database.ConnectionString);
            TestKeys.Configure(host);
        });
        await using var db = database.CreateContext();
        _lastBefore = (await db.AuditLogHeads.SingleAsync()).LastEntryId;
    }

    public async Task DisposeAsync() => await _factory.DisposeAsync();

    [Fact]
    public async Task Commands_are_recorded_with_their_outcome_and_without_secrets()
    {
        var pspId = $"T-{Guid.NewGuid():N}"[..32].ToUpperInvariant();
        string[] register = ["register-psp", "--psp-id", pspId, "--name", "PSP", "--callback-url", "https://psp.test/c", "--return-url", "https://psp.test/r"];

        Assert.Equal(0, await BankCommands.Run(_factory.Services, register));
        Assert.Equal(1, await BankCommands.Run(_factory.Services, register));
        Assert.Equal(0, await BankCommands.Run(_factory.Services,
            ["issue-cards", "--count", "1", "--currency", "RSD", "--balance", "10", "--holder-name", "Ana Anic", "--brand", "VISA", "--expiry", "12/40"]));

        var entries = await NewEntries();
        Assert.Equal(
            [
                (AuditAction.PspRegistered, $"psp:{pspId}", true, null),
                (AuditAction.PspRegistered, $"psp:{pspId}", false, "psp_exists"),
            ],
            entries.Take(2).Select(e => (e.Action, e.Target!, e.Succeeded, e.Details)));
        Assert.All(entries, e => Assert.Equal(($"console:{Environment.UserName}", "console"), (e.Actor, e.Origin)));

        Assert.Equal([AuditAction.AccountOpened, AuditAction.CardIssued], entries.Skip(2).Select(e => e.Action));
        // Only the last four digits of the card number.
        Assert.Matches(@"^card:\*{4}\d{4}$", entries[3].Target);
    }

    [Fact]
    public async Task Refused_sign_ins_and_unsigned_requests_are_recorded_even_when_they_come_at_once()
    {
        const string typedByMistake = "my-secret-password";
        var client = _factory.CreateClient();

        var answers = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => i % 2 == 0
            ? client.PostAsJsonAsync("/api/v1/mobile/login", new { username = typedByMistake, password = typedByMistake })
            : client.PostAsJsonAsync("/api/v1/refunds", new { })));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.Unauthorized, a.StatusCode));
        var entries = await NewEntries();
        Assert.Equal(10, entries.Count(e => (e.Action, e.Actor, e.Succeeded) == (AuditAction.CustomerSignIn, "customer:unknown", false)));
        Assert.Equal(10, entries.Count(e => (e.Action, e.Actor, e.Target, e.Succeeded)
            == (AuditAction.PspRequestRejected, "psp-key:none", "POST /api/v1/refunds", false)));
        Assert.DoesNotContain(entries, e => $"{e.Actor}{e.Target}{e.Details}".Contains(typedByMistake));
        Assert.Null((await Verify()).Problem);
    }

    [Theory]
    [InlineData("UPDATE audit_log SET succeeded = 1 WHERE id = {0}", "was changed")]
    [InlineData("DELETE FROM audit_log WHERE id = {0}", "is missing")]
    [InlineData("DELETE FROM audit_log WHERE id >= {0}", "The log ends at entry")]
    public async Task A_change_made_directly_in_the_database_is_found(string sql, string problem)
    {
        var client = _factory.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            await client.PostAsJsonAsync("/api/v1/refunds", new { });
        }

        Assert.Null((await Verify()).Problem);
        // Rolled back at the end, because the other tests continue the same log.
        Assert.Contains(problem, (await Verify(string.Format(sql, _lastBefore + 2))).Problem);
    }

    private async Task<AuditLogCheck> Verify(string? changeFirst = null)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BankDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        if (changeFirst is not null)
        {
            Assert.NotEqual(0, await db.Database.ExecuteSqlRawAsync(changeFirst));
        }

        return await scope.ServiceProvider.GetRequiredService<AuditLogVerifier>().Verify(CancellationToken.None);
    }

    private async Task<List<AuditLogEntry>> NewEntries()
    {
        await using var db = database.CreateContext();
        return await db.AuditLog.Where(e => e.Id > _lastBefore).OrderBy(e => e.Id).ToListAsync();
    }
}
