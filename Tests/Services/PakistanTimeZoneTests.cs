using Library_Management_System.Services;

namespace Library_Management_System.Tests.Services;

public sealed class PakistanTimeZoneTests
{
    [Fact]
    public void ConvertUtc_UsesPakistanStandardOffset()
    {
        var utc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        var local = PakistanTimeZone.ConvertUtc(utc);

        Assert.Equal(new DateTime(2026, 1, 1, 5, 0, 0), local);
    }
}
