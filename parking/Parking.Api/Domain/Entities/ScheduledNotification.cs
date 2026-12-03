namespace Parking.Api.Domain;

public class ScheduledNotification
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public Guid UserId { get; set; }
    public DateTime NotifyAt { get; set; }
    public DateTime SessionEndsAt { get; set; }
    public NotificationStatus Status { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? ReadAt { get; set; }

    public ParkingSession Session { get; set; } = null!;
    public User User { get; set; } = null!;
}
