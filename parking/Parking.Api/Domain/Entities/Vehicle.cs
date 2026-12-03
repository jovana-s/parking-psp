namespace Parking.Api.Domain;

public class Vehicle
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Plate { get; set; } = string.Empty;
    public string? Label { get; set; }

    public User User { get; set; } = null!;
}
