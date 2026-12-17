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
}
