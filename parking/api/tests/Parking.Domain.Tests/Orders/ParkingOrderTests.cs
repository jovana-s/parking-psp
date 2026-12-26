namespace Parking.Domain.Tests.Orders;

public class ParkingOrderTests
{
    private static readonly DateTime Deadline = new(2026, 12, 26, 10, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(-9, 1)]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(300, 60)]
    public void An_unpaid_order_is_checked_every_minute_and_less_often_after_the_deadline(int minutesAfterDeadline, int expectedWait)
    {
        var order = new ParkingOrder { Status = OrderStatus.PendingPayment, ExpiresAt = Deadline };
        var now = Deadline.AddMinutes(minutesAfterDeadline);

        order.ScheduleNextCheck(now);

        Assert.Equal(now.AddMinutes(expectedWait), order.NextCheckAt);
    }
}
