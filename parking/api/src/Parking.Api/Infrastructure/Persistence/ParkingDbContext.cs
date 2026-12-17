using Microsoft.EntityFrameworkCore;
using Parking.Domain;

namespace Parking.Api.Infrastructure.Persistence;

public class ParkingDbContext(DbContextOptions<ParkingDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Zone> Zones => Set<Zone>();
    public DbSet<ZoneRule> ZoneRules => Set<ZoneRule>();
    public DbSet<Tariff> Tariffs => Set<Tariff>();
    public DbSet<ParkingSession> ParkingSessions => Set<ParkingSession>();
    public DbSet<ParkingOrder> ParkingOrders => Set<ParkingOrder>();
    public DbSet<SessionExtension> SessionExtensions => Set<SessionExtension>();
    public DbSet<NotificationSetting> NotificationSettings => Set<NotificationSetting>();
    public DbSet<ScheduledNotification> ScheduledNotifications => Set<ScheduledNotification>();
    public DbSet<InboxEvent> InboxEvents => Set<InboxEvent>();
    public DbSet<StatusHistoryEntry> StatusHistory => Set<StatusHistoryEntry>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

        b.Entity<User>(e =>
        {
            e.ToTable("users");
            e.Property(x => x.Email).HasMaxLength(255);
            e.Property(x => x.PasswordHash).HasMaxLength(255);
            e.Property(x => x.FullName).HasMaxLength(200);
            e.HasIndex(x => x.Email).IsUnique();
        });

        b.Entity<Vehicle>(e =>
        {
            e.ToTable("vehicles");
            e.Property(x => x.Plate).HasMaxLength(Vehicle.MaxPlateLength);
            e.HasOne(x => x.User).WithMany(u => u.Vehicles).HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.UserId, x.Plate }).IsUnique();
        });

        b.Entity<Zone>(e =>
        {
            e.ToTable("zones");
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Kind).HasConversion<UpperSnakeEnumConverter<ZoneKind>>().HasMaxLength(20);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.TimeZoneId).HasMaxLength(64);
            e.HasIndex(x => x.Code).IsUnique();
        });

        b.Entity<ZoneRule>(e =>
        {
            e.ToTable("zone_rules");
            e.HasKey(x => x.ZoneId);
            e.HasOne(x => x.Zone).WithOne(z => z.Rule).HasForeignKey<ZoneRule>(x => x.ZoneId);
        });

        b.Entity<Tariff>(e =>
        {
            e.ToTable("tariffs");
            e.Property(x => x.Price).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.HasOne(x => x.Zone).WithMany(z => z.Tariffs).HasForeignKey(x => x.ZoneId);
        });

        b.Entity<ParkingSession>(e =>
        {
            e.ToTable("parking_sessions");
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<SessionStatus>>().HasMaxLength(20);
            e.Property(x => x.Version).IsConcurrencyToken();

            // A vehicle can have at most one open (PENDING or ACTIVE) session:
            // the generated column is NULL for closed sessions, and NULLs do not collide in a unique index.
            e.Property(x => x.OpenVehicleKey).HasComputedColumnSql(
                "CASE WHEN `status` IN ('PENDING', 'ACTIVE') THEN `vehicle_id` END", stored: true);
            e.HasIndex(x => x.OpenVehicleKey).IsUnique();

            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            e.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId);
            e.HasOne(x => x.Zone).WithMany().HasForeignKey(x => x.ZoneId);
            e.HasIndex(x => new { x.Status, x.EndsAt });
        });

        b.Entity<ParkingOrder>(e =>
        {
            e.ToTable("parking_orders");
            e.Property(x => x.MerchantOrderId).HasMaxLength(64);
            e.Property(x => x.IdempotencyKey).HasMaxLength(64);
            e.Property(x => x.PspTransactionId).HasMaxLength(64);
            e.Property(x => x.PaymentUrl).HasMaxLength(500);
            e.Property(x => x.RefundIdempotencyKey).HasMaxLength(64);
            e.Property(x => x.GlobalTransactionId).HasMaxLength(64);
            e.Property(x => x.Amount).HasPrecision(18, 2);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.OrderType).HasConversion<UpperSnakeEnumConverter<OrderType>>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<OrderStatus>>().HasMaxLength(20);
            e.Property(x => x.RefundStatus).HasConversion<UpperSnakeEnumConverter<RefundStatus>>().HasMaxLength(20);
            e.HasOne(x => x.Session).WithMany(s => s.Orders).HasForeignKey(x => x.SessionId);

            // Double click protection: one order per merchant order ID and per idempotency key.
            e.HasIndex(x => x.MerchantOrderId).IsUnique();
            e.HasIndex(x => x.IdempotencyKey).IsUnique();
            e.HasIndex(x => x.PspTransactionId).IsUnique();
            e.HasIndex(x => x.RefundIdempotencyKey).IsUnique();
            e.HasIndex(x => new { x.Status, x.NextCheckAt });
        });

        b.Entity<SessionExtension>(e =>
        {
            e.ToTable("session_extensions");
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<ExtensionStatus>>().HasMaxLength(20);

            // A session can have at most one PENDING extension (concurrent extension requests).
            e.Property(x => x.PendingSessionKey).HasComputedColumnSql(
                "CASE WHEN `status` = 'PENDING' THEN `session_id` END", stored: true);
            e.HasIndex(x => x.PendingSessionKey).IsUnique();

            e.HasOne(x => x.Session).WithMany(s => s.Extensions).HasForeignKey(x => x.SessionId);
            e.HasOne(x => x.Order).WithOne(o => o.Extension).HasForeignKey<SessionExtension>(x => x.OrderId);
        });

        b.Entity<NotificationSetting>(e =>
        {
            e.ToTable("notification_settings");
            e.HasKey(x => x.UserId);
            e.HasOne(x => x.User).WithOne(u => u.NotificationSetting).HasForeignKey<NotificationSetting>(x => x.UserId);
        });

        b.Entity<ScheduledNotification>(e =>
        {
            e.ToTable("scheduled_notifications");
            e.Property(x => x.Status).HasConversion<UpperSnakeEnumConverter<NotificationStatus>>().HasMaxLength(20);
            e.HasOne(x => x.Session).WithOne(s => s.ScheduledNotification).HasForeignKey<ScheduledNotification>(x => x.SessionId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId);
            e.HasIndex(x => new { x.Status, x.NotifyAt });
        });

        b.Entity<InboxEvent>(e =>
        {
            e.ToTable("inbox_events");
            e.Property(x => x.EventId).HasMaxLength(100);
            e.Property(x => x.MerchantOrderId).HasMaxLength(64);
            e.Property(x => x.PspTransactionId).HasMaxLength(64);
            e.Property(x => x.EventType).HasMaxLength(50);
            e.HasIndex(x => x.EventId).IsUnique();
        });

        b.Entity<StatusHistoryEntry>(e =>
        {
            e.ToTable("status_history");
            e.Property(x => x.Id).ValueGeneratedOnAdd();
            e.Property(x => x.EntityType).HasConversion<UpperSnakeEnumConverter<HistoryEntityType>>().HasMaxLength(20);
            e.Property(x => x.FromStatus).HasMaxLength(20);
            e.Property(x => x.ToStatus).HasMaxLength(20);
            e.Property(x => x.Source).HasConversion<UpperSnakeEnumConverter<StatusChangeSource>>().HasMaxLength(20);
            e.Property(x => x.Details).HasColumnType("text");
            e.HasOne(x => x.Session).WithMany(s => s.StatusHistory).HasForeignKey(x => x.SessionId);
        });

        SeedData.Apply(b);

        // Deletes are restricted everywhere (MySQL also forbids CASCADE on foreign keys whose column is used
        // by a stored generated column). Notification settings are the only data owned by a user.
        foreach (var fk in b.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
        {
            fk.DeleteBehavior = fk.DeclaringEntityType.ClrType == typeof(NotificationSetting)
                ? DeleteBehavior.Cascade
                : DeleteBehavior.Restrict;
        }

        // snake_case column names (VehicleId becomes vehicle_id).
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
        BumpSessionVersions();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        BumpSessionVersions();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    // Optimistic concurrency: a modified session gets the next version. If another request changed it first,
    // the UPDATE ... WHERE version = <original> matches no row and EF throws DbUpdateConcurrencyException.
    private void BumpSessionVersions()
    {
        foreach (var entry in ChangeTracker.Entries<ParkingSession>().Where(e => e.State == EntityState.Modified))
        {
            var version = entry.Property(x => x.Version);
            version.CurrentValue = version.OriginalValue + 1;
        }
    }
}
