using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Psp.BankIntegration;

/// <summary>
/// The tables of the plug-ins that pay through the bank. They are in the PSP's database, but have their own context and
/// migrations, so the core knows nothing about the bank and does not change when a plug-in needs a table.
/// </summary>
/// <remarks>
/// There is no foreign key to the core's transactions table: the plug-in knows a transaction only by the ID it was given.
/// </remarks>
public sealed class BankDbContext(DbContextOptions<BankDbContext> options) : DbContext(options)
{
    public DbSet<BankRequest> BankRequests => Set<BankRequest>();

    /// <summary>Used by the application and by the tests, so both have the same settings.</summary>
    public static void Configure(DbContextOptionsBuilder options, string connectionString) =>
        options.UseMySql(
            connectionString,
            new MySqlServerVersion(new Version(8, 0, 36)),
            // A separate history, so these migrations do not mix with the core's in the same database.
            mySql => mySql.MigrationsHistoryTable("__bank_migrations_history"));

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<BankRequest>(e =>
        {
            e.ToTable("bank_requests");
            e.HasKey(x => x.TransactionId);
            e.Property(x => x.TransactionId).HasColumnName("transaction_id").ValueGeneratedNever();
            e.Property(x => x.BankMerchantId).HasColumnName("bank_merchant_id").HasMaxLength(64);
            e.Property(x => x.Stan).HasColumnName("stan").HasMaxLength(6).IsFixedLength();
            // MySQL does not keep that a time is UTC, so it is marked again when it is read.
            e.Property(x => x.PspTimestamp).HasColumnName("psp_timestamp").HasConversion(
                new ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc)));
            e.Property(x => x.PaymentId).HasColumnName("payment_id").HasMaxLength(64);
            e.Property(x => x.PaymentUrl).HasColumnName("payment_url").HasMaxLength(500);

            // The key the bank knows the payment by.
            e.HasIndex(x => new { x.BankMerchantId, x.Stan, x.PspTimestamp }).IsUnique();

            // The bank sends the returning customer with this ID.
            e.HasIndex(x => x.PaymentId).IsUnique();
        });

        b.Entity<StanCounter>(e =>
        {
            e.ToTable("stan_counter");
            e.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
            e.Property(x => x.Issued).HasColumnName("issued");
            e.HasData(new StanCounter { Id = 1, Issued = 0 });
        });
    }
}
