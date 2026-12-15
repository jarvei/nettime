using System.Net;
using System.Net.Sockets;

namespace NetTime.Core;

/// <summary>
/// Built-in time server (NTP on UDP 123, RFC 868 on TCP/UDP 37), port of the
/// TRFC868_*ServerThread and TNTPServerThread responders.
/// </summary>
public sealed class TimeServerHost : IAsyncDisposable
{
    private readonly int _ntpPort;
    private readonly int _rfc868Port;
    private readonly Func<bool> _isSynchronized;
    private readonly Func<DateTimeOffset> _lastUpdateUtc;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Action<string>? _log;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Task> _tasks = new();

    public TimeServerHost(
        int ntpPort,
        int rfc868Port,
        Func<bool> isSynchronized,
        Func<DateTimeOffset> lastUpdateUtc,
        Func<DateTimeOffset>? utcNow = null,
        Action<string>? log = null)
    {
        _ntpPort = ntpPort;
        _rfc868Port = rfc868Port;
        _isSynchronized = isSynchronized;
        _lastUpdateUtc = lastUpdateUtc;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _log = log;
    }

    public void Start()
    {
        _tasks.Add(Task.Run(() => RunNtpAsync(_cts.Token)));
        _tasks.Add(Task.Run(() => RunRfc868UdpAsync(_cts.Token)));
        _tasks.Add(Task.Run(() => RunRfc868TcpAsync(_cts.Token)));
    }

    private async Task RunNtpAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, _ntpPort));
            while (!cancellationToken.IsCancellationRequested)
            {
                UdpReceiveResult received;
                try
                {
                    received = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                if (received.Buffer.Length < 48)
                    continue;

                var request = received.Buffer;
                var mode = request[0] & 0x07;
                var version = (request[0] >> 3) & 0x07;
                if (mode != 3 || version > 4)
                    continue;

                var response = new byte[48];
                var synchronized = _isSynchronized();
                var leap = synchronized ? 0 : 3;
                response[0] = (byte)((leap << 6) | (version << 3) | 4);
                // Stratum 15 means "unsynchronized"; a server that does have a sync'd clock is a
                // secondary server (2), never a primary one.
                response[1] = (byte)(synchronized ? 2 : 15);
                response[2] = request[2];        // poll
                response[3] = unchecked((byte)-6); // precision
                // Reference id for stratum >= 2 names the reference clock; we do not track the
                // upstream address, so tag it with our own identifier.
                BinaryUtil.WriteUInt32BigEndian(response, 12, 0x4E54544Du); // "NTTM"

                if (synchronized)
                {
                    var lastUpdate = _lastUpdateUtc();
                    var (referenceSeconds, referenceFraction) = TimeConversion.DateTimeToNtp(lastUpdate);
                    BinaryUtil.WriteUInt32BigEndian(response, 16, referenceSeconds);
                    BinaryUtil.WriteUInt32BigEndian(response, 20, referenceFraction);

                    // Root dispersion grows with the time elapsed since the last sync (16.16 fixed point).
                    var dispersion = _utcNow() - lastUpdate;
                    if (dispersion < TimeSpan.Zero)
                        dispersion = TimeSpan.Zero;
                    if (dispersion > TimeSpan.FromSeconds(1))
                        dispersion = TimeSpan.FromSeconds(1);
                    BinaryUtil.WriteUInt32BigEndian(response, 8, (uint)(dispersion.TotalSeconds * 65536));

                    // Originate timestamp = client's transmit timestamp.
                    request.AsSpan(40, 8).CopyTo(response.AsSpan(24, 8));

                    var (seconds, fraction) = TimeConversion.DateTimeToNtp(_utcNow());
                    BinaryUtil.WriteUInt32BigEndian(response, 32, seconds);
                    BinaryUtil.WriteUInt32BigEndian(response, 36, fraction);
                    BinaryUtil.WriteUInt32BigEndian(response, 40, seconds);
                    BinaryUtil.WriteUInt32BigEndian(response, 44, fraction);
                }

                try
                {
                    await udp.SendAsync(response, response.Length, received.RemoteEndPoint).ConfigureAwait(false);
                }
                catch
                {
                    // One lost reply must not stop the server.
                }
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"NTP server failed: {ex.Message}");
        }
    }

    private async Task RunRfc868UdpAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, _rfc868Port));
            while (!cancellationToken.IsCancellationRequested)
            {
                UdpReceiveResult received;
                try
                {
                    received = await udp.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                var response = new byte[4];
                BinaryUtil.WriteUInt32BigEndian(response, 0, TimeConversion.DateTimeToRfc868(_utcNow()));
                try
                {
                    await udp.SendAsync(response, response.Length, received.RemoteEndPoint).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore a lost reply.
                }
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"RFC 868 UDP server failed: {ex.Message}");
        }
    }

    private async Task RunRfc868TcpAsync(CancellationToken cancellationToken)
    {
        TcpListener? listener = null;
        try
        {
            listener = new TcpListener(IPAddress.Any, _rfc868Port);
            listener.Start();
            while (!cancellationToken.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await listener.AcceptTcpClientAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }

                _ = Task.Run(async () =>
                {
                    using (client)
                    {
                        try
                        {
                            var response = new byte[4];
                            BinaryUtil.WriteUInt32BigEndian(response, 0, TimeConversion.DateTimeToRfc868(_utcNow()));
                            var stream = client.GetStream();
                            await stream.WriteAsync(response, cancellationToken).ConfigureAwait(false);
                        }
                        catch
                        {
                            // Client disconnected or cancelled.
                        }
                    }
                }, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"RFC 868 TCP server failed: {ex.Message}");
        }
        finally
        {
            try
            {
                listener?.Stop();
            }
            catch
            {
                // Ignore.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try
        {
            await Task.WhenAll(_tasks).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
            // Tasks may have already finished or timed out.
        }
        _cts.Dispose();
    }
}
