namespace Library_Management_System.Services;

public static class PakistanTimeZone
{
    private static readonly Lazy<TimeZoneInfo> Zone = new(FindZone);

    public static TimeZoneInfo Info => Zone.Value;

    public static DateTime ConvertUtc(DateTime value)
    {
        var utc = DateTime.SpecifyKind(value, DateTimeKind.Utc);
        return TimeZoneInfo.ConvertTimeFromUtc(utc, Info);
    }

    private static TimeZoneInfo FindZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Pakistan Standard Time");
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("Asia/Karachi");
        }
    }
}
