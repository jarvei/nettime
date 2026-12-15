namespace NetTime.Core;

public sealed class ProbeProgress
{
    public int Total { get; init; }
    public int Checked { get; init; }
    public int Good { get; init; }
    public int Bad { get; init; }
}

/// <summary>Auto-configuration support: read Servers.ini, discover via broadcast and probe hosts.</summary>
public static class AutoConfig
{
    public static async Task<List<ServerTimeData>> ProbeHostsAsync(
        IReadOnlyList<string> hosts,
        int maxConcurrency = 64,
        IProgress<ProbeProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ServerTimeData>();
        var total = hosts.Count;
        var checkedCount = 0;
        var goodCount = 0;
        var badCount = 0;

        progress?.Report(new ProbeProgress { Total = total, Checked = 0, Good = 0, Bad = 0 });

        using var semaphore = new SemaphoreSlim(Math.Max(1, maxConcurrency));
        var tasks = hosts.Select(async host =>
        {
            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                TimeQueryResult result;
                try
                {
                    result = await NtpClient.GetTimeAsync(host, NetTimeConstants.NtpPort, cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    result = TimeQueryResult.Failed;
                }

                lock (results)
                {
                    results.Add(new ServerTimeData
                    {
                        Host = host,
                        TimeUtc = result.TimeUtc,
                        NetLag = result.NetLag,
                        RetrievalTimeUtc = result.RetrievalTimeUtc,
                        Status = result.Status
                    });
                }

                var done = Interlocked.Increment(ref checkedCount);
                if (result.Status == ServerSyncStatus.Good)
                    Interlocked.Increment(ref goodCount);
                else
                    Interlocked.Increment(ref badCount);

                progress?.Report(new ProbeProgress
                {
                    Total = total,
                    Checked = done,
                    Good = Volatile.Read(ref goodCount),
                    Bad = Volatile.Read(ref badCount)
                });
            }
            finally
            {
                semaphore.Release();
            }
        }).ToList();

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    public static async Task<List<ServerTimeData>> FindAllAsync(
        string? serversIniPath,
        bool includeBroadcast = true,
        int maxConcurrency = 64,
        IProgress<ProbeProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var hosts = new List<string>();
        if (!string.IsNullOrWhiteSpace(serversIniPath) && File.Exists(serversIniPath))
            hosts.AddRange(ServersIni.LoadAllHosts(serversIniPath));

        if (includeBroadcast)
        {
            try
            {
                var discovered = await NtpClient.FindServersViaBroadcastAsync(cancellationToken)
                    .ConfigureAwait(false);
                foreach (var host in discovered)
                {
                    if (!hosts.Contains(host, StringComparer.OrdinalIgnoreCase))
                        hosts.Add(host);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // Discovery is optional.
            }
        }

        return await ProbeHostsAsync(hosts, maxConcurrency, progress, cancellationToken).ConfigureAwait(false);
    }
}
