using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Psp.Domain;

namespace Psp.Api.Infrastructure.Persistence;

/// <summary>The PSP database. The conventions at the end apply to every table.</summary>
public sealed class PspDbContext(DbContextOptions<PspDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientApiKey> ClientApiKeys => Set<ClientApiKey>();
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
    public DbSet<ClientPaymentMethod> ClientPaymentMethods => Set<ClientPaymentMethod>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<TransactionEvent> TransactionEvents => Set<TransactionEvent>();
    public DbSet<WebhookMessage> WebhookMessages => Set<WebhookMessage>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<Client>(e =>
        {
            e.ToTable("clients");
            e.Property(x => x.MerchantId).HasMaxLength(32);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<ClientStatus>>().HasMaxLength(20);
            e.Property(x => x.SuccessUrl).HasMaxLength(500);
            e.Property(x => x.FailedUrl).HasMaxLength(500);
            e.Property(x => x.ErrorUrl).HasMaxLength(500);
            e.Property(x => x.WebhookUrl).HasMaxLength(500);
            e.Property(x => x.WebhookSecretEncrypted).HasMaxLength(500);
            e.HasIndex(x => x.MerchantId).IsUnique();
        });

        b.Entity<ClientApiKey>(e =>
        {
            e.ToTable("client_api_keys");
            e.Property(x => x.KeyId).HasMaxLength(64);
            e.Property(x => x.SecretEncrypted).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<ApiKeyStatus>>().HasMaxLength(20);
            e.HasIndex(x => x.KeyId).IsUnique();
            e.HasOne(x => x.Client).WithMany(c => c.ApiKeys).HasForeignKey(x => x.ClientId);
        });

        b.Entity<PaymentMethod>(e =>
        {
            e.ToTable("payment_methods");
            e.Property(x => x.Code).HasMaxLength(32);
            e.Property(x => x.DisplayName).HasMaxLength(100);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<ClientPaymentMethod>(e =>
        {
            e.ToTable("client_payment_methods");
            e.HasKey(x => new { x.ClientId, x.PaymentMethodId });
            e.Property(x => x.ConfigEncrypted).HasMaxLength(2000);
            e.HasOne(x => x.Client).WithMany(c => c.PaymentMethods).HasForeignKey(x => x.ClientId);
            e.HasOne(x => x.PaymentMethod).WithMany().HasForeignKey(x => x.PaymentMethodId);
        });

        b.Entity<Transaction>(e =>
        {
            e.ToTable("transactions");
            e.Property(x => x.MerchantOrderId).HasMaxLength(64);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.AmountHmac).HasMaxLength(128);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<TransactionStatus>>().HasMaxLength(20);
            e.Property(x => x.PaymentToken).HasMaxLength(64);
            e.Property(x => x.GlobalTransactionId).HasMaxLength(64);
            e.Property(x => x.Version).IsConcurrencyToken();

            // One transaction per merchant order: the database guarantees idempotency even for simultaneous requests.
            e.HasIndex(x => new { x.ClientId, x.MerchantOrderId }).IsUnique();
            e.HasIndex(x => x.PaymentToken).IsUnique();
            e.HasIndex(x => x.GlobalTransactionId).IsUnique();

            // For the background job. Finished transactions have no value, so it reads only those that still wait.
            e.HasIndex(x => x.NextCheckAt);

            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
            e.HasOne<PaymentMethod>().WithMany().HasForeignKey(x => x.PaymentMethodId);
            e.HasMany(x => x.Events).WithOne().HasForeignKey(x => x.TransactionId);
            e.Navigation(x => x.Events).UsePropertyAccessMode(PropertyAccessMode.Field);
        });

        b.Entity<TransactionEvent>(e =>
        {
            e.ToTable("transaction_events");
            e.Property(x => x.FromStatus).HasConversion<UpperSnakeEnumConverter<TransactionStatus>>().HasMaxLength(20);
            e.Property(x => x.ToStatus).HasConversion<UpperSnakeEnumConverter<TransactionStatus>>().HasMaxLength(20);
            e.Property(x => x.Source).HasConversion<UpperSnakeEnumConverter<TransactionEventSource>>().HasMaxLength(20);
            e.Property(x => x.Details).HasMaxLength(500);
        });

        b.Entity<WebhookMessage>(e =>
        {
            e.ToTable("webhook_outbox");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Payload).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<WebhookStatus>>().HasMaxLength(20);

            // For the background job: which merchants have due messages, and the due messages of one merchant.
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.HasIndex(x => new { x.ClientId, x.Status, x.NextAttemptAt });

            e.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId);
            e.HasOne<Client>().WithMany().HasForeignKey(x => x.ClientId);
        });

        b.Entity<Refund>(e =>
        {
            e.ToTable("refunds");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.Reason).HasMaxLength(50);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<RefundStatus>>().HasMaxLength(20);
            e.Property(x => x.FailureReason).HasMaxLength(200);
            e.HasIndex(x => x.IdempotencyKey).IsUnique();

            // For the background job. Finished refunds have no value, so it reads only those that still wait.
            e.HasIndex(x => x.NextAttemptAt);

            e.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId);
        });

        b.Entity<DataProtectionKey>(e => e.ToTable("data_protection_keys"));

        SeedData.Apply(b);

        // Deletes are restricted everywhere: payment data and its history are never removed by a cascade.
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }

        // snake_case column names (MerchantOrderId becomes merchant_order_id).
        foreach (var entityType in b.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                property.SetColumnName(SnakeCase.Convert(property.Name));
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        BumpTransactionVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        BumpTransactionVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Optimistic concurrency: a modified transaction gets the next version. If another request (e.g. the bank's
    // callback and the status check at the same moment) changed it first, the UPDATE ... WHERE version = <original>
    // matches no row and EF throws DbUpdateConcurrencyException, so only one of the two changes is saved.
    private void BumpTransactionVersions()
    {
        foreach (var entry in ChangeTracker.Entries<Transaction>().Where(e => e.State == EntityState.Modified))
        {
            var version = entry.Property(x => x.Version);
            version.CurrentValue = version.OriginalValue + 1;
        }
    }
}
