namespace Parking.Domain.Tests.Sessions;

/// <summary>Special case 7. Parking lasts until 12:00, and at 11:55 the driver starts a 60-minute extension, to be paid by 12:05.</summary>
public class ExtendPaidTests
{
    private static readonly DateTime Noon = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(-2, -1)] // paid and confirmed before the end
    [InlineData(-2, 3)]  // the confirmation came after the end
    [InlineData(2, 4)]   // paid after the end, but within the deadline
    [InlineData(2, 59)]  // confirmed in the last minute of the new time
    public void The_time_is_added_to_the_original_end(int paidMinute, int confirmedMinute)
    {
        var (session, extension, rejection) = Confirm(paidMinute, confirmedMinute);

        Assert.Null(rejection);
        Assert.Equal((Noon.AddMinutes(60), 1), (session.EndsAt, session.ExtensionsCount));
        Assert.Equal((ExtensionStatus.Applied, Noon.AddMinutes(60)), (extension.Status, extension.EndsAtAfter));
    }

    [Theory]
    [InlineData(2, 60, true, ExtensionRejection.ConfirmedTooLate)]
    [InlineData(6, 7, true, ExtensionRejection.PaidTooLate)]
    [InlineData(2, 4, false, ExtensionRejection.NoLongerAllowed)]
    public void An_extension_that_cannot_be_given_leaves_the_session_unchanged(
        int paidMinute, int confirmedMinute, bool isAllowedInZone, ExtensionRejection expected)
    {
        var (session, extension, rejection) = Confirm(paidMinute, confirmedMinute, isAllowedInZone);

        Assert.Equal(expected, rejection);
        Assert.Equal((Noon, 0), (session.EndsAt, session.ExtensionsCount));
        Assert.Equal((ExtensionStatus.Rejected, null), (extension.Status, extension.EndsAtAfter));
    }

    private static (ParkingSession, SessionExtension, ExtensionRejection?) Confirm(int paidMinute, int confirmedMinute, bool isAllowedInZone = true)
    {
        var session = new ParkingSession { Status = SessionStatus.Active, StartsAt = Noon.AddHours(-1), EndsAt = Noon };
        var extension = new SessionExtension { AddedMinutes = 60, EndsAtBefore = Noon, Status = ExtensionStatus.Pending };
        var order = new ParkingOrder { Status = OrderStatus.PendingPayment, ExpiresAt = Noon.AddMinutes(5) };
        order.MarkPaid("global-1", Noon.AddMinutes(paidMinute));
        var zone = new Zone { Rule = new ZoneRule { ExtensionAllowed = isAllowedInZone, MaxExtensions = 2, MaxExtensionMinutes = 60 } };

        return (session, extension, session.ExtendPaid(extension, order, zone, Noon.AddMinutes(confirmedMinute)));
    }
}
