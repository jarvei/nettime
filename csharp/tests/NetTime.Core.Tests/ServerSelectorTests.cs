using NetTime.Core;

namespace NetTime.Core.Tests;

public class ServerSelectorTests
{
    /// <summary>
    /// A zero-lag best server (loopback/LAN) used to make the acceptance window zero and drop
    /// every other candidate, leaving a single server for the median.
    /// </summary>
    [Fact]
    public void SelectServersKeepsSeveralServersWhenBestNetLagIsZero()
    {
        var pool = new List<ServerTimeData>
        {
            Data("local", 0, 0),
            Data("near", 0, 5),
            Data("far", 0, 10)
        };

        var selected = ServerSelector.SelectServers(pool, NetTimeConstants.MaxServers);

        Assert.True(selected.Count >= 2, $"expected several servers, got {selected.Count}");
    }

    private static ServerTimeData Data(string host, int secondOffset, int netLagMs, DateTimeOffset? retrieval = null)
    {
        var baseTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        return new ServerTimeData
        {
            Host = host,
            TimeUtc = baseTime.AddSeconds(secondOffset),
            NetLag = TimeSpan.FromMilliseconds(netLagMs),
            RetrievalTimeUtc = retrieval ?? baseTime,
            Status = ServerSyncStatus.Good
        };
    }

    [Fact]
    public void NormalizeTimesAdvancesByRetrievalAge()
    {
        var retrieval = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var now = retrieval.AddSeconds(30);
        var item = Data("a", 0, 10, retrieval);

        ServerSelector.NormalizeTimes(new[] { item }, now);

        Assert.Equal(now, item.TimeUtc);
    }

    [Fact]
    public void SelectServersPrefersLowestNetLag()
    {
        var pool = new List<ServerTimeData>
        {
            Data("slow", 0, 200),
            Data("fast", 0, 10),
            Data("medium", 0, 30),
            Data("fast2", 0, 12),
            Data("fast3", 0, 15)
        };

        var selected = ServerSelector.SelectServers(pool);

        Assert.Equal(3, selected.Count);
        Assert.Equal("fast", selected[0].Host);
        Assert.DoesNotContain(selected, s => s.Host == "slow");
        Assert.Equal(2, pool.Count);
        Assert.Equal(5, selected.Count + pool.Count);
    }

    [Fact]
    public void SelectServersDiscardsOutlierTimes()
    {
        var pool = new List<ServerTimeData>();
        for (var i = 0; i < 20; i++)
            pool.Add(Data($"ok{i}", 0, 10 + i));
        pool.Add(Data("bad1", 60, 1));
        pool.Add(Data("bad2", 60, 1));

        var selected = ServerSelector.SelectServers(pool, max: 5);

        Assert.NotEmpty(selected);
        Assert.DoesNotContain(selected, s => s.Host.StartsWith("bad"));
    }

    [Fact]
    public void SelectServersMutatesPoolForMoreButton()
    {
        var pool = new List<ServerTimeData>
        {
            Data("a", 0, 10),
            Data("b", 0, 11),
            Data("c", 0, 12),
            Data("d", 0, 13),
            Data("e", 0, 14),
            Data("f", 0, 15)
        };

        var first = ServerSelector.SelectServers(pool, max: 3);
        Assert.Equal(3, first.Count);

        var second = ServerSelector.SelectServers(pool, max: 3);
        Assert.Equal(3, second.Count);
        Assert.Empty(pool);
        Assert.Equal(6, first.Concat(second).Select(s => s.Host).Distinct().Count());
    }
}
