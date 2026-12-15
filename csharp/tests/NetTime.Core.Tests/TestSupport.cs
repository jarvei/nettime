using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using NetTime.Core;

namespace NetTime.Core.Tests;

/// <summary>Shared helpers for the protocol tests: free ports and a scriptable NTP responder.</summary>
internal static class TestPorts
{
    public static int FreeUdp()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }

    public static int FreeTcpAndUdp()
    {
        int port;
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();
            port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
        }

        try
        {
            using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
            return port;
        }
        catch
        {
            return FreeTcpAndUdp();
        }
    }
}

/// <summary>
/// Minimal UDP NTP responder used to feed the client deliberately broken packets
/// (bad stratum, alarm condition, kiss-o'-death, wrong originate timestamp).
/// </summary>
internal sealed class FakeNtpServer : IAsyncDisposable
{
    private readonly UdpClient _udp;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    public int Stratum { get; init; } = 1;
    public int LeapIndicator { get; init; }
    public string? ReferenceId { get; init; }
    public bool EchoOrigin { get; init; } = true;
    public TimeSpan Delay { get; init; } = TimeSpan.Zero;

    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

    public FakeNtpServer()
    {
        _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        _loop = Task.Run(LoopAsync);
    }

    private async Task LoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            UdpReceiveResult received;
            try
            {
                received = await _udp.ReceiveAsync(_cts.Token);
            }
            catch
            {
                return;
            }

            if (Delay > TimeSpan.Zero)
            {
                try
                {
                    await Task.Delay(Delay, _cts.Token);
                }
                catch
                {
                    return;
                }
            }

            var reply = BuildReply(received.Buffer);
            try
            {
                await _udp.SendAsync(reply, received.RemoteEndPoint, _cts.Token);
            }
            catch
            {
                // client gone
            }
        }
    }

    private byte[] BuildReply(byte[] request)
    {
        var p = new byte[48];
        p[0] = (byte)((LeapIndicator << 6) | (3 << 3) | 4); // LI, VN=3, Mode=4 (server)
        p[1] = (byte)Stratum;
        p[2] = request[2];
        p[3] = unchecked((byte)-6);

        if (ReferenceId is not null)
            System.Text.Encoding.ASCII.GetBytes(ReferenceId).CopyTo(p, 12);

        var (seconds, fraction) = TimeConversion.DateTimeToNtp(DateTimeOffset.UtcNow);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(16, 4), seconds);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(20, 4), fraction);

        if (EchoOrigin)
        {
            request.AsSpan(40, 8).CopyTo(p.AsSpan(24, 8));
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(24, 4), seconds + 7);
            BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(28, 4), fraction);
        }

        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(32, 4), seconds);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(36, 4), fraction);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(40, 4), seconds);
        BinaryPrimitives.WriteUInt32BigEndian(p.AsSpan(44, 4), fraction);
        return p;
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { await _loop.WaitAsync(TimeSpan.FromSeconds(2)); } catch { }
        _udp.Dispose();
        _cts.Dispose();
    }
}
