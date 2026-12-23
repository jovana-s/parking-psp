using Microsoft.EntityFrameworkCore;
using Psp.Api.Infrastructure.Persistence;
using Psp.BankIntegration;
using Testcontainers.MySql;

namespace Psp.Api.Tests.Persistence;

/// <summary>
/// Starts a temporary MySQL container with all migrations applied (Docker must be running).
/// The container is shared by all tests in the collection, so every test must use its own data (e.g. unique order IDs).
/// </summary>
public sealed class DatabaseFixture : IAsyncLifetime
{
    private readonly MySqlContainer _container = new MySqlBuilder("mysql:8.0").Build();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var db = CreateContext();
        await db.Database.MigrateAsync();

        await using var bankDb = CreateBankContext();
        await bankDb.Database.MigrateAsync();
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();

    public string ConnectionString => _container.GetConnectionString();

    public BankDbContext CreateBankContext()
    {
        var options = new DbContextOptionsBuilder<BankDbContext>();
        BankDbContext.Configure(options, ConnectionString);
        return new BankDbContext(options.Options);
    }

    public PspDbContext CreateContext() => new(
        new DbContextOptionsBuilder<PspDbContext>()
            .UseMySql(ConnectionString, new MySqlServerVersion(new Version(8, 0, 36)))
            .Options);
}

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<DatabaseFixture>
{
    public const string Name = "database";
}
