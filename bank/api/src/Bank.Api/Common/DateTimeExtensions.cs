namespace Bank.Api.Common;

public static class DateTimeExtensions
{
    /// <summary>
    /// The contract with the PSP uses milliseconds. Without this the first answer would have a slightly different time from the
    /// one read from the database later.
    /// </summary>
    public static DateTime ToMilliseconds(this DateTime utc) => new(utc.Ticks - utc.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
}
