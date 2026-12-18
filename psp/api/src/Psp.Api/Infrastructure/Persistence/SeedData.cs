using Microsoft.EntityFrameworkCore;
using Psp.Domain;

namespace Psp.Api.Infrastructure.Persistence;

/// <summary>
/// Data that is part of the PSP itself: the catalogue of payment methods, one per plug-in. Merchants and their
/// keys are not here, because they contain secrets and belong to each environment, never to the migrations.
/// </summary>
public static class SeedData
{
    public static readonly Guid CardMethodId = new("6b1f0c2e-4d3a-4e5b-9c7d-1a2b3c4d5e01");
    public static readonly Guid QrMethodId = new("6b1f0c2e-4d3a-4e5b-9c7d-1a2b3c4d5e02");

    public static void Apply(ModelBuilder b)
    {
        b.Entity<PaymentMethod>().HasData(
            new PaymentMethod { Id = CardMethodId, Code = "CARD", DisplayName = "Payment card", Enabled = true },
            new PaymentMethod { Id = QrMethodId, Code = "QR_IPS", DisplayName = "IPS QR code", Enabled = true });
    }
}
