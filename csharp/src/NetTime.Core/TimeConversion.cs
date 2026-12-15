namespace NetTime.Core;

/// <summary>
/// Converts between .NET UTC instants and the wire time formats used by NTP and RFC 868.
/// NTP and RFC 868 timestamps are seconds since 1900-01-01T00:00:00Z.  RFC 868 has no
/// fraction field.  The 32-bit second field rolls over in 2036; the conversion applies
/// the NTP era rule (MSB clear => era 1, 2036-2104) so the port stays valid past 2036.
/// </summary>
public static class TimeConversion
{
    private static readonly DateTimeOffset Epoch1900 = new(1900, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Epoch1970 = new(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private const long TicksPerSecond = TimeSpan.TicksPerSecond;
    private const ulong FractionScale = 1UL << 32;

    public static DateTimeOffset NtpToDateTime(uint seconds, uint fraction)
    {
        long totalSeconds = seconds;
        if (seconds < 0x80000000u)
            totalSeconds += 1L << 32; // era 1: 2036-02-07 .. 2104-02-26

        var extraTicks = (long)((ulong)fraction * TicksPerSecond / FractionScale);
        return Epoch1900.AddTicks(totalSeconds * TicksPerSecond + extraTicks);
    }

    public static (uint Seconds, uint Fraction) DateTimeToNtp(DateTimeOffset time)
    {
        var utcTicks = time.UtcDateTime.Ticks;
        var elapsedTicks = utcTicks - Epoch1900.UtcDateTime.Ticks;
        if (elapsedTicks < 0)
            elapsedTicks = 0;
        var seconds = unchecked((uint)(elapsedTicks / TicksPerSecond));
        var within = elapsedTicks % TicksPerSecond;
        var fraction = (uint)((ulong)within * FractionScale / TicksPerSecond);
        return (seconds, fraction);
    }

    public static DateTimeOffset Rfc868ToDateTime(uint seconds)
    {
        long totalSeconds = seconds;
        if (seconds < 0x80000000u)
            totalSeconds += 1L << 32;
        return Epoch1900.AddSeconds(totalSeconds);
    }

    public static uint DateTimeToRfc868(DateTimeOffset time)
    {
        var elapsedTicks = time.UtcDateTime.Ticks - Epoch1900.UtcDateTime.Ticks;
        if (elapsedTicks < 0)
            return 0;
        return unchecked((uint)(elapsedTicks / TicksPerSecond));
    }

    public static DateTimeOffset UnixTimeToDateTime(uint seconds) => Epoch1970.AddSeconds(seconds);

    public static uint DateTimeToUnixTime(DateTimeOffset time)
    {
        var elapsedTicks = time.UtcDateTime.Ticks - Epoch1970.UtcDateTime.Ticks;
        if (elapsedTicks < 0)
            return 0;
        return unchecked((uint)(elapsedTicks / TicksPerSecond));
    }

    public static TimeSpan SecondsApart(DateTimeOffset a, DateTimeOffset b) => (a - b).Duration();
}
