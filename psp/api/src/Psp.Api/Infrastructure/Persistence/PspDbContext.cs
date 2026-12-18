using Microsoft.EntityFrameworkCore;

namespace Psp.Api.Infrastructure.Persistence;

/// <summary>The PSP database. The conventions below apply to every table that is added.</summary>
public sealed class PspDbContext(DbContextOptions<PspDbContext> options) : DbContext(options)
{
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        base.OnModelCreating(b);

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
}
