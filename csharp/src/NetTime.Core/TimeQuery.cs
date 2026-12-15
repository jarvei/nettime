namespace NetTime.Core;

public static class TimeQuery
{
    public static Task<TimeQueryResult> GetTimeFromServerAsync(
        ServerDef server,
        CancellationToken cancellationToken = default)
    {
        var host = server.Hostname?.Trim() ?? "";
        if (host.Length == 0)
        {
            return Task.FromResult(new TimeQueryResult
            {
                Status = ServerSyncStatus.Unconfigured,
                RetrievalTimeUtc = DateTimeOffset.UtcNow
            });
        }

        var port = server.Port is > 0 and <= 65535
            ? server.Port
            : ServerConfig.DefaultPortForProtocol(server.Protocol);

        return server.Protocol switch
        {
            TimeProtocol.Ntp => NtpClient.GetTimeAsync(host, port, cancellationToken),
            TimeProtocol.Rfc868Tcp => Rfc868Client.GetTimeAsync(host, port, udp: false, cancellationToken),
            TimeProtocol.Rfc868Udp => Rfc868Client.GetTimeAsync(host, port, udp: true, cancellationToken),
            _ => Task.FromResult(new TimeQueryResult
            {
                Status = ServerSyncStatus.Unconfigured,
                RetrievalTimeUtc = DateTimeOffset.UtcNow
            })
        };
    }
}

public sealed class ServerTimeData
{
    public string Host { get; set; } = "";
    public DateTimeOffset TimeUtc { get; set; }
    public TimeSpan NetLag { get; set; }
    public DateTimeOffset RetrievalTimeUtc { get; set; }
    public ServerSyncStatus Status { get; set; } = ServerSyncStatus.Unconfigured;
}

public sealed class BestTimeResult
{
    public SyncStatus Status { get; init; } = SyncStatus.CreateUnsynchronized();
    public DateTimeOffset TimeUtc { get; init; }
    public DateTimeOffset RetrievalTimeUtc { get; init; }
}
