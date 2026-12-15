namespace NetTime.Core;

/// <summary>
/// Port of NormalizeTimes, SortServerData, FigureBestKnownTime and the AutoConfig
/// selection heuristic from NetTimeCommon.pas / timewrap.pas / autoconfig.pas.
/// </summary>
public static class ServerSelector
{
    public static void NormalizeTimes(IList<ServerTimeData> data, DateTimeOffset? now = null)
    {
        if (data.Count == 0)
            return;

        var current = now ?? DateTimeOffset.UtcNow;
        foreach (var item in data)
        {
            if (item.Status == ServerSyncStatus.Good)
                item.TimeUtc += current - item.RetrievalTimeUtc;
        }
    }

    public static void SortServerData(IList<ServerTimeData> data, ServerDataSort which, bool ascending)
    {
        if (data.Count < 2)
            return;

        var sorted = ascending
            ? which == ServerDataSort.ByTime
                ? data.OrderBy(d => d.TimeUtc).ToList()
                : data.OrderBy(d => d.NetLag).ToList()
            : which == ServerDataSort.ByTime
                ? data.OrderByDescending(d => d.TimeUtc).ToList()
                : data.OrderByDescending(d => d.NetLag).ToList();

        for (var i = 0; i < sorted.Count; i++)
            data[i] = sorted[i];
    }

    public static async Task<BestTimeResult> FigureBestKnownTimeAsync(
        IReadOnlyList<ServerDef> servers,
        CancellationToken cancellationToken = default,
        Func<bool>? haveLocalAddress = null)
    {
        var status = SyncStatus.CreateUnsynchronized();
        var count = Math.Min(servers.Count, NetTimeConstants.MaxServers);
        var now = DateTimeOffset.UtcNow;

        if (count == 0)
        {
            return new BestTimeResult
            {
                Status = status,
                TimeUtc = now,
                RetrievalTimeUtc = now
            };
        }

        if (!(haveLocalAddress ?? NetworkUtil.HaveLocalAddress)())
        {
            for (var i = 0; i < count; i++)
                status.ServerStatus[i] = ServerSyncStatus.Failed;

            return new BestTimeResult
            {
                Status = status,
                TimeUtc = now,
                RetrievalTimeUtc = now
            };
        }

        var tasks = new Task<TimeQueryResult>[count];
        for (var i = 0; i < count; i++)
            tasks[i] = TimeQuery.GetTimeFromServerAsync(servers[i], cancellationToken);

        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Individual clients already convert failures into Failed results.
        }

        var good = new List<ServerTimeData>();
        for (var i = 0; i < count; i++)
        {
            var result = tasks[i].IsCompletedSuccessfully
                ? tasks[i].Result
                : TimeQueryResult.Failed;

            status.ServerStatus[i] = result.Status;
            if (result.Status == ServerSyncStatus.Good)
            {
                good.Add(new ServerTimeData
                {
                    Host = servers[i].Hostname,
                    TimeUtc = result.TimeUtc,
                    NetLag = result.NetLag,
                    RetrievalTimeUtc = result.RetrievalTimeUtc,
                    Status = ServerSyncStatus.Good
                });
            }
        }

        if (good.Count == 0)
        {
            status.Synchronized = false;
            return new BestTimeResult
            {
                Status = status,
                TimeUtc = DateTimeOffset.UtcNow,
                RetrievalTimeUtc = DateTimeOffset.UtcNow
            };
        }

        status.Synchronized = true;
        var calcNow = DateTimeOffset.UtcNow;
        NormalizeTimes(good, calcNow);
        SortServerData(good, ServerDataSort.ByTime, ascending: true);
        var best = good[good.Count / 2].TimeUtc;

        return new BestTimeResult
        {
            Status = status,
            TimeUtc = best,
            RetrievalTimeUtc = DateTimeOffset.UtcNow
        };
    }

    /// <summary>
    /// Selects up to <paramref name="max"/> servers from the pool and removes the
    /// selected entries from it, so the AutoConfig "More" button can ask for the next batch.
    /// </summary>
    public static List<ServerTimeData> SelectServers(List<ServerTimeData> pool, int max = NetTimeConstants.MaxServers)
    {
        if (pool.Count == 0)
            return new List<ServerTimeData>();

        var working = pool.ToList();

        if (working.Count >= 3)
        {
            SortServerData(working, ServerDataSort.ByTime, ascending: true);
            var p = (9 * working.Count) / 10;
            if (p >= working.Count) p = working.Count - 1;
            var timeRef = working[p].TimeUtc;
            while (p < working.Count && (working[p].TimeUtc - timeRef) < TimeSpan.FromMilliseconds(10))
                p++;
            working = working.Take(p).ToList();

            SortServerData(working, ServerDataSort.ByTime, ascending: false);
            p = (9 * working.Count) / 10;
            if (p >= working.Count) p = working.Count - 1;
            timeRef = working[p].TimeUtc;
            while (p < working.Count && (timeRef - working[p].TimeUtc) < TimeSpan.FromMilliseconds(10))
                p++;
            working = working.Take(p).ToList();
        }

        if (working.Count == 0)
            return new List<ServerTimeData>();

        SortServerData(working, ServerDataSort.ByNetLag, ascending: true);
        var q = 1;
        // Acceptance window = twice the best lag. A zero-lag best server (loopback or LAN) makes
        // that window zero and drops every other usable server, so give it a small floor.
        var windowTicks = working[0].NetLag.Ticks * 2;
        if (windowTicks < TimeSpan.FromMilliseconds(1).Ticks)
            windowTicks = TimeSpan.FromMilliseconds(50).Ticks;
        var capTicks = Math.Min(TimeSpan.FromDays(5).Ticks, windowTicks);
        while (q < working.Count && working[q].NetLag.Ticks <= capTicks)
            q++;
        working = working.Take(q).ToList();

        SortServerData(working, ServerDataSort.ByNetLag, ascending: true);
        var selected = working.Take(Math.Min(max, working.Count)).ToList();
        foreach (var item in selected)
            pool.Remove(item);
        return selected;
    }
}
