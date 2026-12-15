using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace NetTime.Core;

public sealed class TimeQueryResult
{
    public ServerSyncStatus Status { get; init; } = ServerSyncStatus.Failed;
    public DateTimeOffset TimeUtc { get; init; }
    public TimeSpan NetLag { get; init; }
    public DateTimeOffset RetrievalTimeUtc { get; init; }

    public static TimeQueryResult Failed => new()
    {
        Status = ServerSyncStatus.Failed,
        TimeUtc = default,
        NetLag = TimeSpan.Zero,
        RetrievalTimeUtc = DateTimeOffset.UtcNow
    };
}

/// <summary>SNTP/NTP v3 UDP client, a direct port of ntptime.pas.</summary>
public static class NtpClient
{
    public const int PacketSize = 48;
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public static async Task<TimeQueryResult> GetTimeAsync(
        string host,
        int port = NetTimeConstants.NtpPort,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        try
        {
            var addresses = await NetworkUtil.ResolveAsync(host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0)
                return TimeQueryResult.Failed;

            foreach (var address in addresses)
            {
                var result = await TryAddressAsync(address, port, cancellationToken, timeout ?? DefaultTimeout)
                    .ConfigureAwait(false);
                if (result.Status == ServerSyncStatus.Good)
                    return result;
            }

            return TimeQueryResult.Failed;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TimeQueryResult.Failed;
        }
        catch
        {
            return TimeQueryResult.Failed;
        }
    }

    private static async Task<TimeQueryResult> TryAddressAsync(
        IPAddress address,
        int port,
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        try
        {
            using var socket = new Socket(address.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken).ConfigureAwait(false);

            var request = new byte[PacketSize];
            request[0] = 3 << 3 | 3; // LI=0, VN=3, Mode=3 (client)

            var t1 = DateTimeOffset.UtcNow;
            var (seconds, fraction) = TimeConversion.DateTimeToNtp(t1);
            BinaryUtil.WriteUInt32BigEndian(request, 40, seconds);
            BinaryUtil.WriteUInt32BigEndian(request, 44, fraction);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            var stopwatch = Stopwatch.StartNew();
            await socket.SendAsync(request, SocketFlags.None, timeoutCts.Token).ConfigureAwait(false);

            var buffer = new byte[512];
            var received = await socket.ReceiveAsync(buffer, SocketFlags.None, timeoutCts.Token).ConfigureAwait(false);
            stopwatch.Stop();

            if (received < PacketSize)
                return TimeQueryResult.Failed;

            // RFC 5905: discard replies that must not be used as a time source.
            var leapIndicator = (buffer[0] >> 6) & 0x03;
            var mode = buffer[0] & 0x07;
            var stratum = buffer[1];
            if (mode is not (4 or 5))
                return TimeQueryResult.Failed;      // not a server/broadcast reply
            if (leapIndicator == 3)
                return TimeQueryResult.Failed;      // the server itself is not synchronized
            if (stratum is 0 or > 15)
                return TimeQueryResult.Failed;      // kiss-o'-death (0) or invalid (16+)

            var transmitSeconds = BinaryUtil.ReadUInt32BigEndian(buffer, 40);
            if (transmitSeconds == 0)
                return TimeQueryResult.Failed;

            // The originate field must echo the transmit timestamp we sent; anything else is
            // a stray, replayed or spoofed packet.
            if (BinaryUtil.ReadUInt32BigEndian(buffer, 24) != seconds ||
                BinaryUtil.ReadUInt32BigEndian(buffer, 28) != fraction)
                return TimeQueryResult.Failed;

            var t4 = t1 + stopwatch.Elapsed;
            var receiveSeconds = BinaryUtil.ReadUInt32BigEndian(buffer, 32);
            var receiveFraction = BinaryUtil.ReadUInt32BigEndian(buffer, 36);
            var transmitFraction = BinaryUtil.ReadUInt32BigEndian(buffer, 44);
            var t2 = TimeConversion.NtpToDateTime(receiveSeconds, receiveFraction);
            var t3 = TimeConversion.NtpToDateTime(transmitSeconds, transmitFraction);

            // RFC 5905-style delay/offset, equivalent to T3 + delay/2 for the server time at T4.
            var delay = (t4 - t1) - (t3 - t2);
            if (delay < TimeSpan.Zero)
                delay = TimeSpan.Zero;

            var serverTime = t3 + TimeSpan.FromTicks(delay.Ticks / 2);
            return new TimeQueryResult
            {
                Status = ServerSyncStatus.Good,
                TimeUtc = serverTime,
                NetLag = delay,
                RetrievalTimeUtc = DateTimeOffset.UtcNow
            };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TimeQueryResult.Failed;
        }
        catch
        {
            return TimeQueryResult.Failed;
        }
    }

    /// <summary>
    /// Broadcasts an NTP client request to 255.255.255.255:123 and collects responders
    /// for two seconds, mirroring FindServersViaBroadcast in ntptime.pas.
    /// </summary>
    public static async Task<List<string>> FindServersViaBroadcastAsync(CancellationToken cancellationToken = default)
    {
        var results = new List<string>();
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.EnableBroadcast = true;

            var request = new byte[PacketSize];
            request[0] = 3 << 3 | 3;
            var (seconds, fraction) = TimeConversion.DateTimeToNtp(DateTimeOffset.UtcNow);
            BinaryUtil.WriteUInt32BigEndian(request, 40, seconds);
            BinaryUtil.WriteUInt32BigEndian(request, 44, fraction);

            await udp.SendAsync(request, request.Length, new IPEndPoint(IPAddress.Broadcast, NetTimeConstants.NtpPort))
                .ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
            var myHostName = Dns.GetHostName();

            while (!timeoutCts.IsCancellationRequested)
            {
                UdpReceiveResult response;
                try
                {
                    response = await udp.ReceiveAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                if (response.Buffer.Length < PacketSize)
                    continue;

                string name;
                try
                {
                    var entry = await Dns.GetHostEntryAsync(response.RemoteEndPoint.Address)
                        .WaitAsync(TimeSpan.FromMilliseconds(750), cancellationToken)
                        .ConfigureAwait(false);
                    name = string.IsNullOrWhiteSpace(entry.HostName)
                        ? response.RemoteEndPoint.Address.ToString()
                        : entry.HostName;
                }
                catch
                {
                    name = response.RemoteEndPoint.Address.ToString();
                }

                if (!string.Equals(name, myHostName, StringComparison.OrdinalIgnoreCase) &&
                    !results.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    results.Add(name);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Broadcast is best-effort; a firewall or missing route must not fail autoconfig.
        }

        return results;
    }
}
