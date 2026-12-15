using NetTime.Core;

namespace NetTime.Core.Tests;

public class TimeConversionTests
{
    [Fact]
    public void NtpRoundTripWholeSeconds()
    {
        var instant = new DateTimeOffset(2026, 1, 1, 12, 34, 56, TimeSpan.Zero);
        var (seconds, fraction) = TimeConversion.DateTimeToNtp(instant);
        var result = TimeConversion.NtpToDateTime(seconds, fraction);
        Assert.Equal(instant, result);
    }

    [Fact]
    public void NtpRoundTripFractionalSecond()
    {
        var instant = new DateTimeOffset(2026, 6, 15, 8, 0, 0, 500, TimeSpan.Zero);
        var (seconds, fraction) = TimeConversion.DateTimeToNtp(instant);
        var result = TimeConversion.NtpToDateTime(seconds, fraction);
        Assert.Equal(instant, result);
    }

    [Fact]
    public void NtpEraRolloverAfter2036()
    {
        var instant = new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var (seconds, _) = TimeConversion.DateTimeToNtp(instant);
        Assert.True(seconds < 0x80000000u); // wrapped 32-bit seconds
        var result = TimeConversion.NtpToDateTime(seconds, 0);
        Assert.Equal(instant, result);
    }

    [Fact]
    public void Rfc868RoundTrip()
    {
        var instant = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        var seconds = TimeConversion.DateTimeToRfc868(instant);
        Assert.Equal(instant, TimeConversion.Rfc868ToDateTime(seconds));
    }

    [Fact]
    public void Rfc868EraRolloverAfter2036()
    {
        var instant = new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var seconds = TimeConversion.DateTimeToRfc868(instant);
        Assert.True(seconds < 0x80000000u);
        Assert.Equal(instant, TimeConversion.Rfc868ToDateTime(seconds));
    }

    [Fact]
    public void UnixRoundTrip()
    {
        var instant = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var seconds = TimeConversion.DateTimeToUnixTime(instant);
        Assert.Equal(instant, TimeConversion.UnixTimeToDateTime(seconds));
    }

    [Fact]
    public void SecondsApartIsAbsolute()
    {
        var a = new DateTimeOffset(2026, 1, 1, 0, 0, 10, TimeSpan.Zero);
        var b = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(10), TimeConversion.SecondsApart(a, b));
        Assert.Equal(TimeSpan.FromSeconds(10), TimeConversion.SecondsApart(b, a));
    }
}
