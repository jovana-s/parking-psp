namespace Parking.Domain;

public class Vehicle
{
    public const int MaxPlateLength = 12;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public string Plate { get; set; } = string.Empty;

    public User User { get; set; } = null!;

    /// <summary>"bg 123-ab" and "BG123AB" are the same plate: upper case, without spaces and hyphens.</summary>
    public static string NormalizePlate(string? plate) =>
        string.Concat((plate ?? string.Empty).Where(c => c is not (' ' or '-'))).ToUpperInvariant();
}
