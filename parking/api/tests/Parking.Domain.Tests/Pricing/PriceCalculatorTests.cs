namespace Parking.Domain.Tests.Pricing;

public class PriceCalculatorTests
{
    private static readonly TimeZoneInfo Belgrade = TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");

    // Like the red zone: Mon-Sat 07-21, 120 RSD/h before 14:00 and 100 RSD/h after.
    private static readonly Zone RedZone = new()
    {
        Code = "Z1",
        Rule = new ZoneRule
        {
            MinMinutes = 30, MaxMinutes = 120, StepMinutes = 30,
            BillingStart = new TimeOnly(7, 0), BillingEnd = new TimeOnly(21, 0), BillingDays = WeekDays.MonToSat,
        },
        Tariffs =
        [
            new Tariff { Days = WeekDays.MonToSat, TimeFrom = new(7, 0), TimeTo = new(14, 0), Price = 120m, UnitMinutes = 60 },
            new Tariff { Days = WeekDays.MonToSat, TimeFrom = new(14, 0), TimeTo = new(21, 0), Price = 100m, UnitMinutes = 60 },
        ],
    };

    [Theory]
    [InlineData(9, 0, 60, 120)]      // one tariff
    [InlineData(13, 30, 60, 110)]    // 30 min at 120/h + 30 min at 100/h
    [InlineData(20, 30, 120, 50)]    // only the 30 minutes before 21:00 are charged
    public void Each_minute_costs_the_tariff_valid_at_that_time(int hour, int minute, int minutes, decimal expected)
    {
        var start = ThursdayAt(hour, minute);

        var quote = PriceCalculator.Calculate(RedZone, start, minutes).Quote!;

        Assert.Equal(expected, quote.Amount);
        Assert.Equal(start.AddMinutes(minutes), quote.EndsAtUtc);
    }

    [Theory]
    [InlineData(29)]   // shorter than the minimum
    [InlineData(45)]   // not a multiple of the 30-minute step
    [InlineData(150)]  // longer than the maximum
    public void Durations_against_the_zone_rules_are_rejected(int minutes)
    {
        var result = PriceCalculator.Calculate(RedZone, ThursdayAt(10, 0), minutes);

        Assert.Equal(PricingError.DurationNotAllowed, result.Error);
    }

    [Fact]
    public void Parking_cannot_start_outside_billing_hours()
    {
        Assert.Equal(PricingError.OutsideBillingHours, PriceCalculator.Calculate(RedZone, ThursdayAt(21, 0), 60).Error);
        Assert.Equal(PricingError.OutsideBillingHours, PriceCalculator.Calculate(RedZone, ThursdayAt(6, 59), 60).Error);
        // Sunday is not a billing day.
        Assert.Equal(PricingError.OutsideBillingHours, PriceCalculator.Calculate(RedZone, ThursdayAt(10, 0).AddDays(3), 60).Error);
    }

    [Fact]
    public void Billing_hours_follow_local_time_in_summer_too()
    {
        // 07:00 in Belgrade is 05:00 UTC in summer and 06:00 UTC in winter.
        var summerMorning = TimeZoneInfo.ConvertTimeToUtc(new DateTime(2027, 7, 15, 7, 0, 0), Belgrade);

        Assert.Equal(120m, PriceCalculator.Calculate(RedZone, summerMorning, 60).Quote!.Amount);
    }

    /// <summary>Thursday, 17 December 2026, local time in Belgrade, as UTC.</summary>
    private static DateTime ThursdayAt(int hour, int minute) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 17, hour, minute, 0), Belgrade);
}
