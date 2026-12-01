namespace Hospital.Data;

/// <summary>
/// The hospital operates on Turkey time (UTC+3, no DST). Cloud hosts such as Render run in UTC,
/// so "today" and "now" for scheduling rules are always computed in the hospital's time zone.
/// </summary>
public static class HospitalClock
{
    public static TimeZoneInfo Zone { get; } = ResolveZone();

    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);

    public static DateOnly Today => DateOnly.FromDateTime(Now);

    private static TimeZoneInfo ResolveZone()
    {
        foreach (var id in new[] { "Europe/Istanbul", "Turkey Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.CreateCustomTimeZone("TRT", TimeSpan.FromHours(3), "Turkey Time", "Turkey Time");
    }
}
