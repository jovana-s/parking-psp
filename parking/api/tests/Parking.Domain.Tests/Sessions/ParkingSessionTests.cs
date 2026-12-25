namespace Parking.Domain.Tests.Sessions;

public class ParkingSessionTests
{
    private static readonly DateTime EndsAt = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void An_active_session_expires_when_its_time_runs_out()
    {
        var session = new ParkingSession { Status = SessionStatus.Active, EndsAt = EndsAt };

        Assert.Equal(SessionStatus.Active, session.EffectiveStatus(EndsAt.AddSeconds(-1)));
        Assert.Equal(SessionStatus.Expired, session.EffectiveStatus(EndsAt));
    }

    [Fact]
    public void Paid_parking_runs_from_the_moment_of_payment()
    {
        var session = new ParkingSession { Status = SessionStatus.Pending };
        var paidAt = EndsAt.AddMinutes(-60);

        Assert.True(session.StartPaidParking(paidAt, 60, nowUtc: paidAt.AddMinutes(2))); // confirmed 2 minutes later

        Assert.Equal((SessionStatus.Active, paidAt, EndsAt), (session.Status, session.StartsAt, session.EndsAt));
        Assert.Throws<InvalidOperationException>(() => session.StartPaidParking(paidAt, 60, paidAt));
    }

    [Fact]
    public void Parking_is_not_given_when_the_confirmation_comes_after_the_paid_time()
    {
        var session = new ParkingSession { Status = SessionStatus.Pending };

        Assert.False(session.StartPaidParking(EndsAt.AddMinutes(-60), 60, nowUtc: EndsAt));

        Assert.Equal((SessionStatus.Cancelled, (DateTime?)null), (session.Status, session.StartsAt));
    }
}
