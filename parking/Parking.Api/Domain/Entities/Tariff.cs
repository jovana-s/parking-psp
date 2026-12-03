namespace Parking.Api.Domain;

public class Tariff
{
    public Guid Id { get; set; }
    public Guid ZoneId { get; set; }
    public WeekDays Days { get; set; }
    /// <summary>Start of the tariff window (inclusive).</summary>
    public TimeOnly TimeFrom { get; set; }
    /// <summary>End of the tariff window (exclusive).</summary>
    public TimeOnly TimeTo { get; set; }
    public decimal Price { get; set; }
    public int UnitMinutes { get; set; }
    public string Currency { get; set; } = "RSD";

    public Zone Zone { get; set; } = null!;
}
