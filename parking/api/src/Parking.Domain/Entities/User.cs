namespace Parking.Domain;

public class User
{
    public const int MinPasswordLength = 12;
    /// <summary>Hashing is slow on purpose, so the input must be limited.</summary>
    public const int MaxPasswordLength = 128;

    public Guid Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }

    public List<Vehicle> Vehicles { get; set; } = [];
    public NotificationSetting? NotificationSetting { get; set; }

    /// <summary>The form in which emails are stored and searched, so that Ana@x.com and ana@x.com are the same account.</summary>
    public static string NormalizeEmail(string? email) => email?.Trim().ToLowerInvariant() ?? string.Empty;
}
