namespace Parking.Api.Domain;

/// <summary>Day-of-week mask (Mon = 1 ... Sun = 64). Stored in the database as an integer.</summary>
[Flags]
public enum WeekDays
{
    None = 0,
    Mon = 1,
    Tue = 2,
    Wed = 4,
    Thu = 8,
    Fri = 16,
    Sat = 32,
    Sun = 64,
    MonToFri = Mon | Tue | Wed | Thu | Fri,
    MonToSat = MonToFri | Sat,
    All = MonToSat | Sun,
}
