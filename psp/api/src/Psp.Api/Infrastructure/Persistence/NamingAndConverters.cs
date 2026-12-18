using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Psp.Api.Infrastructure.Persistence;

public static partial class SnakeCase
{
    /// <summary>Converts PascalCase to snake_case (MerchantOrderId becomes merchant_order_id).</summary>
    public static string Convert(string name) =>
        PascalBoundary().Replace(name, "$1_$2").ToLowerInvariant();

    [GeneratedRegex("([a-z0-9])([A-Z])")]
    private static partial Regex PascalBoundary();
}

/// <summary>Stores an enum as UPPER_SNAKE text (AwaitingPayment becomes AWAITING_PAYMENT).</summary>
public sealed class UpperSnakeEnumConverter<TEnum>()
    : ValueConverter<TEnum, string>(v => ToText(v), s => FromDb(s))
    where TEnum : struct, Enum
{
    public static string ToText(TEnum value) =>
        Regex.Replace(value.ToString(), "([a-z0-9])([A-Z])", "$1_$2").ToUpperInvariant();

    private static TEnum FromDb(string text) =>
        Enum.GetValues<TEnum>().First(v => ToText(v) == text);
}

/// <summary>
/// All times are stored in UTC, but MySQL does not keep that information. Without this, a time read from the
/// database would be sent to the client without "Z" and could be read as local time.
/// </summary>
public sealed class UtcDateTimeConverter()
    : ValueConverter<DateTime, DateTime>(v => v, v => DateTime.SpecifyKind(v, DateTimeKind.Utc));
