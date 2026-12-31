using Bank.Domain;
using Microsoft.EntityFrameworkCore;

namespace Bank.Api.Infrastructure.Persistence;

/// <summary>The bank database. The conventions at the end apply to every table.</summary>
public sealed class BankDbContext(DbContextOptions<BankDbContext> options) : DbContext(options)
{
    public DbSet<PspClient> PspClients => Set<PspClient>();
    public DbSet<PspClientKey> PspClientKeys => Set<PspClientKey>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Merchant> Merchants => Set<Merchant>();
    public DbSet<Card> Cards => Set<Card>();
    public DbSet<PaymentRequest> PaymentRequests => Set<PaymentRequest>();
    public DbSet<QrPayment> QrPayments => Set<QrPayment>();
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<BankTransaction> BankTransactions => Set<BankTransaction>();
    public DbSet<Hold> Holds => Set<Hold>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();
    public DbSet<AuditLogHead> AuditLogHeads => Set<AuditLogHead>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<PspClient>(e =>
        {
            e.ToTable("psp_clients");
            e.Property(x => x.PspId).HasMaxLength(32);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<PspStatus>>().HasMaxLength(20);
            e.Property(x => x.CallbackUrl).HasMaxLength(500);
            e.Property(x => x.ReturnUrl).HasMaxLength(500);
            e.Property(x => x.CallbackSecretEncrypted).HasMaxLength(500);
            e.HasIndex(x => x.PspId).IsUnique();
        });

        b.Entity<PspClientKey>(e =>
        {
            e.ToTable("psp_client_keys");
            e.Property(x => x.KeyId).HasMaxLength(64);
            e.Property(x => x.SecretEncrypted).HasMaxLength(500);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<PspKeyStatus>>().HasMaxLength(20);
            e.HasIndex(x => x.KeyId).IsUnique();
            e.HasOne(x => x.PspClient).WithMany(c => c.Keys).HasForeignKey(x => x.PspClientId);
        });

        b.Entity<Customer>(e =>
        {
            e.ToTable("customers");
            e.Property(x => x.Username).HasMaxLength(50);
            e.Property(x => x.PasswordHash).HasMaxLength(100);
            e.Property(x => x.FullName).HasMaxLength(100);
            e.HasIndex(x => x.Username).IsUnique();
        });

        b.Entity<Account>(e =>
        {
            // The last line of defense: whatever the code does, an account can never go below zero.
            e.ToTable("accounts", t => t.HasCheckConstraint("ck_accounts_funds", "reserved >= 0 AND balance >= reserved"));
            e.Property(x => x.AccountNumber).HasMaxLength(18).IsFixedLength();
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.AccountType).HasConversion<UpperSnakeEnumConverter<AccountType>>().HasMaxLength(20);
            e.Property(x => x.Balance).HasPrecision(18, 2);
            e.Property(x => x.Reserved).HasPrecision(18, 2);
            e.HasIndex(x => x.AccountNumber).IsUnique();
            // One account per customer (also a unique index), so it is always clear which one the app pays from.
            e.HasOne<Customer>().WithOne().HasForeignKey<Account>(x => x.CustomerId);
        });

        b.Entity<Merchant>(e =>
        {
            e.ToTable("merchants");
            e.Property(x => x.MerchantId).HasMaxLength(32);
            e.Property(x => x.Name).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<MerchantStatus>>().HasMaxLength(20);
            e.HasIndex(x => x.MerchantId).IsUnique();
            e.HasOne(x => x.PspClient).WithMany().HasForeignKey(x => x.PspClientId);
            // One account per merchant (also a unique index).
            e.HasOne(x => x.Account).WithOne().HasForeignKey<Merchant>(x => x.AccountId);
        });

        b.Entity<Card>(e =>
        {
            e.ToTable("cards");
            e.Property(x => x.PanEncrypted).HasMaxLength(200);
            e.Property(x => x.PanHash).HasMaxLength(64).IsFixedLength();
            e.Property(x => x.Last4).HasMaxLength(4).IsFixedLength();
            e.Property(x => x.HolderName).HasMaxLength(100);
            e.Property(x => x.Brand).HasConversion<UpperSnakeEnumConverter<CardBrand>>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<CardStatus>>().HasMaxLength(20);
            e.HasIndex(x => x.PanHash).IsUnique();
            e.HasOne(x => x.Account).WithMany().HasForeignKey(x => x.AccountId);
        });

        b.Entity<PaymentRequest>(e =>
        {
            e.ToTable("payment_requests");
            e.Property(x => x.PaymentId).HasMaxLength(64);
            e.Property(x => x.Stan).HasMaxLength(6).IsFixedLength();
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.PayMethod).HasConversion<UpperSnakeEnumConverter<PayMethod>>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<PaymentRequestStatus>>().HasMaxLength(20);

            e.HasIndex(x => x.PaymentId).IsUnique();
            // The same request sent twice, even at the same moment, can never open two payments.
            e.HasIndex(x => new { x.MerchantRef, x.Stan, x.PspTimestamp }).IsUnique();

            e.HasOne<Merchant>().WithMany().HasForeignKey(x => x.MerchantRef);
        });

        b.Entity<QrPayment>(e =>
        {
            e.ToTable("qr_payments");
            e.Property(x => x.Reference).HasMaxLength(25);
            e.Property(x => x.IpsText).HasMaxLength(500);
            e.Property(x => x.AmountRsd).HasPrecision(18, 2);
            // A scanned code always leads to exactly one payment.
            e.HasIndex(x => x.Reference).IsUnique();
            e.HasOne<PaymentRequest>().WithOne().HasForeignKey<QrPayment>(x => x.PaymentRequestId);
            e.HasOne<ExchangeRate>().WithMany().HasForeignKey(x => x.ExchangeRateId);
        });

        b.Entity<ExchangeRate>(e =>
        {
            e.ToTable("exchange_rates");
            e.Property(x => x.BaseCurrency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.QuoteCurrency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.Rate).HasPrecision(18, 6);
            e.Property(x => x.Source).HasMaxLength(100);
            e.HasIndex(x => new { x.BaseCurrency, x.QuoteCurrency, x.FetchedAt });
        });

        b.Entity<BankTransaction>(e =>
        {
            e.ToTable("bank_transactions");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<BankTransactionStatus>>().HasMaxLength(20);
            e.Property(x => x.DeclineReason).HasConversion<UpperSnakeEnumConverter<DeclineReason>>().HasMaxLength(30);
            e.HasIndex(x => x.GlobalTransactionId).IsUnique();
            // At most one outcome per payment request (also a unique index), so it can never be charged twice.
            e.HasOne<PaymentRequest>().WithOne().HasForeignKey<BankTransaction>(x => x.PaymentRequestId);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.PayerAccountId);
            e.HasOne<Card>().WithMany().HasForeignKey(x => x.CardId);
        });

        b.Entity<Hold>(e =>
        {
            e.ToTable("holds");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<HoldStatus>>().HasMaxLength(20);
            e.HasOne<BankTransaction>().WithOne().HasForeignKey<Hold>(x => x.BankTransactionId);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId);
        });

        b.Entity<Refund>(e =>
        {
            e.ToTable("refunds");
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(x => x.Reason).HasMaxLength(50);
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            // At most one refund per payment (also a unique index), so the money can never be given back twice.
            e.HasOne<BankTransaction>().WithOne().HasForeignKey<Refund>(x => x.BankTransactionId);
        });

        b.Entity<AuditLogEntry>(e =>
        {
            e.ToTable("audit_log");
            // Numbered by the code, without gaps.
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Actor).HasMaxLength(AuditLogEntry.MaxActorLength);
            e.Property(x => x.Action).HasConversion<UpperSnakeEnumConverter<AuditAction>>().HasMaxLength(30);
            e.Property(x => x.Target).HasMaxLength(AuditLogEntry.MaxTargetLength);
            e.Property(x => x.Origin).HasMaxLength(AuditLogEntry.MaxOriginLength);
            e.Property(x => x.Details).HasMaxLength(AuditLogEntry.MaxDetailsLength);
            e.Property(x => x.PreviousHash).HasMaxLength(100);
            e.Property(x => x.Hash).HasMaxLength(100);
            e.HasIndex(x => x.OccurredAt);
        });

        b.Entity<AuditLogHead>(e =>
        {
            e.ToTable("audit_log_head");
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.LastHash).HasMaxLength(100);
            e.HasData(new AuditLogHead { Id = AuditLogHead.SingleId });
        });

        // Deletes are restricted everywhere: payment data is never removed by a cascade.
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
        {
            fk.DeleteBehavior = DeleteBehavior.Restrict;
        }

        // snake_case column names (PaymentId becomes payment_id).
        foreach (var entityType in b.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                property.SetColumnName(SnakeCase.Convert(property.Name));
            }
        }
    }
}
