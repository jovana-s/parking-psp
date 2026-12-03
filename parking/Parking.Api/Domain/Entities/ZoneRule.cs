namespace Parking.Api.Domain;

public class ZoneRule
{
    public Guid ZoneId { get; set; }
    public int MinMinutes { get; set; }
    public int MaxMinutes { get; set; }
    /// <summary>Allowed duration step (e.g. 30 means 30, 60, 90... minutes).</summary>
    public int StepMinutes { get; set; }
    public TimeOnly BillingStart { get; set; }
    public TimeOnly BillingEnd { get; set; }
    public WeekDays BillingDays { get; set; }
    public bool ExtensionAllowed { get; set; }
    public int MaxExtensions { get; set; }
    public int MaxExtensionMinutes { get; set; }

    public Zone Zone { get; set; } = null!;
}
