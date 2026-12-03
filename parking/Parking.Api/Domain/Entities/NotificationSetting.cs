namespace Parking.Api.Domain;

public class NotificationSetting
{
    public Guid UserId { get; set; }
    public int MinutesBefore { get; set; } = 5;
    public bool EmailEnabled { get; set; } = true;
    public bool InAppEnabled { get; set; } = true;

    public User User { get; set; } = null!;
}
