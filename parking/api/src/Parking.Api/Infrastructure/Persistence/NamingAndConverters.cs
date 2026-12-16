using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Parking.Api.Infrastructure.Persistence;

public static partial class SnakeCase
{
    /// <summary>Converts PascalCase to snake_case (VehicleId becomes vehicle_id).</summary>
    public static string Convert(string name) =>
        PascalBoundary().Replace(name, "$1_$2").ToLowerInvariant();

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex PascalBoundary();
}

/// <summary>Stores an enum as UPPER_SNAKE text (PendingPayment becomes PENDING_PAYMENT).</summary>
public sealed class UpperSnakeEnumConverter<TEnum>()
    : ValueConverter<TEnum, string>(v => ToDb(v), s => FromDb(s))
    where TEnum : struct, Enum
{
    private static string ToDb(TEnum value) =>
        Regex.Replace(value.ToString(), "([a-z0-9])([A-Z])", "$1_$2").ToUpperInvariant();

    private static TEnum FromDb(string text) =>
        Enum.GetValues<TEnum>().First(v => ToDb(v) == text);
}
