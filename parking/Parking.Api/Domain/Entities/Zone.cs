namespace Parking.Api.Domain;

public class Zone
{
    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public ZoneKind Kind { get; set; }
    public string Currency { get; set; } = "RSD";
    /// <summary>IANA time zone ID in which the billing times are interpreted.</summary>
    public string TimeZoneId { get; set; } = "Europe/Belgrade";
    public bool IsActive { get; set; } = true;

    public ZoneRule? Rule { get; set; }
    public List<Tariff> Tariffs { get; set; } = [];
}
