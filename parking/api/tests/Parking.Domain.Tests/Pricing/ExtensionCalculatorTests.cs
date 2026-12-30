namespace Parking.Domain.Tests.Pricing;

public class ExtensionCalculatorTests
{
    private static readonly TimeZoneInfo Belgrade = TimeZoneInfo.FindSystemTimeZoneById("Europe/Belgrade");

    [Fact]
    public void An_extension_continues_where_the_paid_time_ends()
    {
        // The driver extends at 13:00, but the paid time ends at 13:30: 30 min at 120/h, then 30 min at 100/h.
        var result = ExtensionCalculator.Calculate(Session(endsAt: At(13, 30)), RedZone(), At(13, 0));

        Assert.Null(result.Error);
        Assert.Equal([(30, 60m, At(14, 0)), (60, 110m, At(14, 30))], result.Quotes.Select(q => (q.Minutes, q.Amount, q.EndsAtUtc)));
    }

    [Fact]
    public void Only_an_active_session_can_be_extended()
    {
        var pending = Session(At(13, 0));
        pending.Status = SessionStatus.Pending;
        pending.EndsAt = null;

        Assert.Equal(ExtensionError.SessionNotActive, ExtensionCalculator.Calculate(pending, RedZone(), At(12, 0)).Error);
        // The time has run out, even if the background job has not closed the session yet.
        Assert.Equal(ExtensionError.SessionNotActive, ExtensionCalculator.Calculate(Session(At(13, 0)), RedZone(), At(13, 0)).Error);
    }

    [Fact]
    public void The_zone_decides_whether_and_how_many_times_parking_is_extended()
    {
        var forbidden = RedZone();
        forbidden.Rule!.ExtensionAllowed = false;

        Assert.Equal(ExtensionError.NotAllowedInZone, ExtensionCalculator.Calculate(Session(At(13, 0)), forbidden, At(12, 0)).Error);
        Assert.Null(ExtensionCalculator.Calculate(Session(At(13, 0), extensions: 1), RedZone(), At(12, 0)).Error);
        Assert.Equal(ExtensionError.LimitReached, ExtensionCalculator.Calculate(Session(At(13, 0), extensions: 2), RedZone(), At(12, 0)).Error);
    }

    [Fact]
    public void There_is_nothing_to_extend_when_parking_lasts_until_billing_ends()
    {
        Assert.Equal(ExtensionError.NotNeeded, ExtensionCalculator.Calculate(Session(At(21, 0)), RedZone(), At(20, 0)).Error);

        // Only the last 15 minutes before 21:00 are charged.
        Assert.All(ExtensionCalculator.Calculate(Session(At(20, 45)), RedZone(), At(20, 0)).Quotes, q => Assert.Equal(25m, q.Amount));
    }

    private static Zone RedZone() => new()
    {
        Code = "Z1",
        Rule = new ZoneRule
        {
            MinMinutes = 30, MaxMinutes = 120, StepMinutes = 30,
            BillingStart = new TimeOnly(7, 0), BillingEnd = new TimeOnly(21, 0), BillingDays = WeekDays.MonToSat,
            ExtensionAllowed = true, MaxExtensions = 2, MaxExtensionMinutes = 60,
        },
        Tariffs =
        [
            new Tariff { Days = WeekDays.MonToSat, TimeFrom = new(7, 0), TimeTo = new(14, 0), Price = 120m, UnitMinutes = 60 },
            new Tariff { Days = WeekDays.MonToSat, TimeFrom = new(14, 0), TimeTo = new(21, 0), Price = 100m, UnitMinutes = 60 },
        ],
    };

    private static ParkingSession Session(DateTime endsAt, int extensions = 0) =>
        new() { Status = SessionStatus.Active, StartsAt = endsAt.AddHours(-1), EndsAt = endsAt, ExtensionsCount = extensions };

    /// <summary>Thursday, 17 December 2026, local time in Belgrade, as UTC.</summary>
    private static DateTime At(int hour, int minute) =>
        TimeZoneInfo.ConvertTimeToUtc(new DateTime(2026, 12, 17, hour, minute, 0), Belgrade);
}
