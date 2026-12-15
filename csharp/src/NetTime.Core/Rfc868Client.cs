using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace NetTime.Core;

/// <summary>RFC 868 ("traditional Unix time") TCP and UDP client, port of unixtime.pas.</summary>
public static class Rfc868Client
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    public static Task<TimeQueryResult> GetTimeAsync(
        string host,
        int port = NetTimeConstants.Rfc868Port,
        bool udp = false,
        CancellationToken cancellationToken = default,
        TimeSpan? timeout = null)
    {
        return QueryAsync(host, port, udp, cancellationToken, timeout ?? DefaultTimeout);
    }

    private static async Task<TimeQueryResult> QueryAsync(
        string host,
        int port,
        bool udp,
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        try
        {
            var addresses = await NetworkUtil.ResolveAsync(host, cancellationToken).ConfigureAwait(false);
            if (addresses.Length == 0)
                return TimeQueryResult.Failed;

            foreach (var address in addresses)
            {
                var result = await TryAddressAsync(address, port, udp, cancellationToken, timeout).ConfigureAwait(false);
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
        bool udp,
        CancellationToken cancellationToken,
        TimeSpan timeout)
    {
        try
        {
            using var socket = new Socket(
                address.AddressFamily,
                udp ? SocketType.Dgram : SocketType.Stream,
                udp ? ProtocolType.Udp : ProtocolType.Tcp);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            await socket.ConnectAsync(new IPEndPoint(address, port), timeoutCts.Token).ConfigureAwait(false);

            if (udp)
            {
                // The original sends a zero-filled 4-byte datagram; RFC 868 servers
                // accept either an empty datagram or arbitrary payload.
                var probe = new byte[4];
                await socket.SendAsync(probe, SocketFlags.None, timeoutCts.Token).ConfigureAwait(false);
            }

            // Time only the query/response exchange: over TCP the handshake is not network lag,
            // and counting it would move the clock by half an RTT.
            var stopwatch = Stopwatch.StartNew();

            var buffer = new byte[4];
            var offset = 0;
            while (offset < buffer.Length)
            {
                var read = await socket.ReceiveAsync(
                    buffer.AsMemory(offset, buffer.Length - offset),
                    SocketFlags.None,
                    timeoutCts.Token).ConfigureAwait(false);
                if (read <= 0)
                    return TimeQueryResult.Failed;
                offset += read;
            }

            stopwatch.Stop();
            var seconds = BinaryUtil.ReadUInt32BigEndian(buffer, 0);
            var netLag = stopwatch.Elapsed;
            var serverTime = TimeConversion.Rfc868ToDateTime(seconds) + TimeSpan.FromTicks(netLag.Ticks / 2);

            return new TimeQueryResult
            {
                Status = ServerSyncStatus.Good,
                TimeUtc = serverTime,
                NetLag = netLag,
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
}
