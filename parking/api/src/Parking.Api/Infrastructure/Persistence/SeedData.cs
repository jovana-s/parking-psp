using Microsoft.EntityFrameworkCore;
using Parking.Domain;

namespace Parking.Api.Infrastructure.Persistence;

/// <summary>Reference data inserted by the migrations: parking zones, their rules and tariffs.</summary>
public static class SeedData
{
    public static readonly Guid Zone1Id = Guid.Parse("10000000-0000-0000-0000-000000000001");
    public static readonly Guid Zone2Id = Guid.Parse("10000000-0000-0000-0000-000000000002");
    public static readonly Guid Zone3Id = Guid.Parse("10000000-0000-0000-0000-000000000003");
    public static readonly Guid HospitalId = Guid.Parse("10000000-0000-0000-0000-000000000004");
    public static readonly Guid AirportId = Guid.Parse("10000000-0000-0000-0000-000000000005");

    public static void Apply(ModelBuilder b)
    {
        var billingStart = new TimeOnly(7, 0);
        var billingEnd = new TimeOnly(21, 0);

        b.Entity<Zone>().HasData(
            new Zone { Id = Zone1Id, Code = "Z1", Name = "Zone 1 (Red)", Kind = ZoneKind.Zone },
            new Zone { Id = Zone2Id, Code = "Z2", Name = "Zone 2 (Yellow)", Kind = ZoneKind.Zone },
            new Zone { Id = Zone3Id, Code = "Z3", Name = "Zone 3 (Green)", Kind = ZoneKind.Zone },
            new Zone { Id = HospitalId, Code = "HOSP", Name = "Hospital car park", Kind = ZoneKind.Location },
            // Priced in EUR: used to test the conversion to RSD for QR payments.
            new Zone { Id = AirportId, Code = "AIRP", Name = "Airport car park", Kind = ZoneKind.Location, Currency = "EUR" });

        b.Entity<ZoneRule>().HasData(
            new ZoneRule
            {
                ZoneId = Zone1Id, MinMinutes = 30, MaxMinutes = 120, StepMinutes = 30,
                BillingStart = billingStart, BillingEnd = billingEnd, BillingDays = WeekDays.MonToSat,
                ExtensionAllowed = true, MaxExtensions = 2, MaxExtensionMinutes = 60,
            },
            new ZoneRule
            {
                ZoneId = Zone2Id, MinMinutes = 30, MaxMinutes = 180, StepMinutes = 30,
                BillingStart = billingStart, BillingEnd = billingEnd, BillingDays = WeekDays.MonToSat,
                ExtensionAllowed = true, MaxExtensions = 2, MaxExtensionMinutes = 60,
            },
            new ZoneRule
            {
                ZoneId = Zone3Id, MinMinutes = 30, MaxMinutes = 240, StepMinutes = 30,
                BillingStart = billingStart, BillingEnd = billingEnd, BillingDays = WeekDays.MonToSat,
                ExtensionAllowed = true, MaxExtensions = 3, MaxExtensionMinutes = 120,
            },
            // No extensions allowed here: used to test the "extension not allowed" rule.
            new ZoneRule
            {
                ZoneId = HospitalId, MinMinutes = 30, MaxMinutes = 60, StepMinutes = 30,
                BillingStart = billingStart, BillingEnd = billingEnd, BillingDays = WeekDays.All,
                ExtensionAllowed = false, MaxExtensions = 0, MaxExtensionMinutes = 0,
            },
            new ZoneRule
            {
                ZoneId = AirportId, MinMinutes = 30, MaxMinutes = 240, StepMinutes = 30,
                BillingStart = billingStart, BillingEnd = billingEnd, BillingDays = WeekDays.All,
                ExtensionAllowed = true, MaxExtensions = 2, MaxExtensionMinutes = 120,
            });

        // Prices are per UnitMinutes. Zone 1 has two time windows with different prices.
        b.Entity<Tariff>().HasData(
            new Tariff
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000001"), ZoneId = Zone1Id, Days = WeekDays.MonToSat,
                TimeFrom = new TimeOnly(7, 0), TimeTo = new TimeOnly(14, 0), Price = 120m, UnitMinutes = 60,
            },
            new Tariff
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000002"), ZoneId = Zone1Id, Days = WeekDays.MonToSat,
                TimeFrom = new TimeOnly(14, 0), TimeTo = new TimeOnly(21, 0), Price = 100m, UnitMinutes = 60,
            },
            new Tariff
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000003"), ZoneId = Zone2Id, Days = WeekDays.MonToSat,
                TimeFrom = billingStart, TimeTo = billingEnd, Price = 80m, UnitMinutes = 60,
            },
            new Tariff
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000004"), ZoneId = Zone3Id, Days = WeekDays.MonToSat,
                TimeFrom = billingStart, TimeTo = billingEnd, Price = 50m, UnitMinutes = 60,
            },
            new Tariff
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000005"), ZoneId = HospitalId, Days = WeekDays.All,
                TimeFrom = billingStart, TimeTo = billingEnd, Price = 100m, UnitMinutes = 60,
            },
            new Tariff
            {
                Id = Guid.Parse("20000000-0000-0000-0000-000000000006"), ZoneId = AirportId, Days = WeekDays.All,
                TimeFrom = billingStart, TimeTo = billingEnd, Price = 2m, UnitMinutes = 60, Currency = "EUR",
            });
    }
}
