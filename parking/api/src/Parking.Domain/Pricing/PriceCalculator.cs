namespace Parking.Domain;

public enum PricingError
{
    DurationNotAllowed,
    OutsideBillingHours,
}

public sealed record PriceQuote(DateTime StartsAtUtc, DateTime EndsAtUtc, int Minutes, decimal Amount, string Currency);

/// <summary>Either a price or the reason why parking cannot start.</summary>
public sealed record PricingResult(PriceQuote? Quote, PricingError? Error)
{
    public static implicit operator PricingResult(PriceQuote quote) => new(quote, null);

    public static implicit operator PricingResult(PricingError error) => new(null, error);
}

/// <summary>
/// Calculates the parking price minute by minute: each minute costs the price of the tariff valid at that
/// moment (local time of the zone), and minutes outside the billing hours are free.
/// </summary>
public static class PriceCalculator
{
    public static PricingResult Calculate(Zone zone, DateTime startsAtUtc, int minutes)
    {
        var rule = RuleOf(zone);

        if (minutes < rule.MinMinutes || minutes > rule.MaxMinutes || minutes % rule.StepMinutes != 0)
        {
            return PricingError.DurationNotAllowed;
        }

        if (!IsBillingTime(zone, startsAtUtc))
        {
            return PricingError.OutsideBillingHours;
        }

        return Quote(zone, startsAtUtc, minutes);
    }

    /// <summary>Whether parking is charged at that moment.</summary>
    public static bool IsBillingTime(Zone zone, DateTime utc) =>
        IsBillingTime(RuleOf(zone), ToLocal(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeZoneInfo.FindSystemTimeZoneById(zone.TimeZoneId)));

    /// <summary>Only the price, without checking whether the zone allows such parking.</summary>
    public static PriceQuote Quote(Zone zone, DateTime startsAtUtc, int minutes)
    {
        var rule = RuleOf(zone);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(zone.TimeZoneId);
        var start = DateTime.SpecifyKind(startsAtUtc, DateTimeKind.Utc);

        var amount = 0m;
        for (var minute = 0; minute < minutes; minute++)
        {
            var local = ToLocal(start.AddMinutes(minute), timeZone);
            if (!IsBillingTime(rule, local))
            {
                continue;
            }

            var tariff = zone.Tariffs.FirstOrDefault(t => HasDay(t.Days, local) && IsWithin(TimeOnly.FromDateTime(local), t.TimeFrom, t.TimeTo))
                ?? throw new InvalidOperationException($"Zone {zone.Code} has no tariff for {local:ddd HH:mm}.");
            amount += tariff.Price / tariff.UnitMinutes;
        }

        return new PriceQuote(start, start.AddMinutes(minutes), minutes,
            Math.Round(amount, 2, MidpointRounding.AwayFromZero), zone.Currency);
    }

    private static ZoneRule RuleOf(Zone zone) =>
        zone.Rule ?? throw new InvalidOperationException($"Zone {zone.Code} has no rules.");

    private static DateTime ToLocal(DateTime utc, TimeZoneInfo timeZone) => TimeZoneInfo.ConvertTimeFromUtc(utc, timeZone);

    private static bool IsBillingTime(ZoneRule rule, DateTime local) =>
        HasDay(rule.BillingDays, local) && IsWithin(TimeOnly.FromDateTime(local), rule.BillingStart, rule.BillingEnd);

    private static bool HasDay(WeekDays days, DateTime local) => days.HasFlag(ToWeekDay(local.DayOfWeek));

    // The start is included and the end is not: at 14:00 the afternoon tariff already applies.
    private static bool IsWithin(TimeOnly time, TimeOnly from, TimeOnly to) => time >= from && time < to;

    private static WeekDays ToWeekDay(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => WeekDays.Mon,
        DayOfWeek.Tuesday => WeekDays.Tue,
        DayOfWeek.Wednesday => WeekDays.Wed,
        DayOfWeek.Thursday => WeekDays.Thu,
        DayOfWeek.Friday => WeekDays.Fri,
        DayOfWeek.Saturday => WeekDays.Sat,
        _ => WeekDays.Sun,
    };
}
