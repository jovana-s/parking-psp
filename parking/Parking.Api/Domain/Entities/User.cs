namespace Parking.Api.Domain;

public class User
{
    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public List<Vehicle> Vehicles { get; set; } = [];
    public NotificationSetting? NotificationSetting { get; set; }
}
