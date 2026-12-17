namespace Parking.Domain;

public static class PaymentDeadline
{
    public static readonly TimeSpan PaymentWindow = TimeSpan.FromMinutes(10);

    /// <summary>10 minutes after the order is created, but no later than the end of billing in the zone that day.</summary>
    public static DateTime Calculate(Zone zone, DateTime nowUtc)
    {
        var rule = zone.Rule ?? throw new InvalidOperationException($"Zone {zone.Code} has no rules.");
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(zone.TimeZoneId);
        var now = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);

        var localToday = TimeZoneInfo.ConvertTimeFromUtc(now, timeZone).Date;
        var billingEnd = TimeZoneInfo.ConvertTimeToUtc(localToday.Add(rule.BillingEnd.ToTimeSpan()), timeZone);

        var deadline = now.Add(PaymentWindow);
        return deadline < billingEnd ? deadline : billingEnd;
    }
}
