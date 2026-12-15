using System.Net;
using System.Net.Sockets;
using NetTime.Core;

namespace NetTime.Core.Tests;

/// <summary>
/// The NTP client used to accept any 48-byte reply as a time source. These tests pin the
/// RFC 5905 checks: leap indicator, stratum, kiss-o'-death and the originate timestamp.
/// </summary>
public class ProtocolValidationTests
{
    [Fact]
    public async Task NtpClient_RejectsUnsynchronizedServer_Stratum16()
    {
        // RFC 5905 §7.3: stratum 16 means "unsynchronized" (15 is still a valid, if deep, source).
        await using var server = new FakeNtpServer { Stratum = 16, LeapIndicator = 0 };

        var result = await NtpClient.GetTimeAsync("127.0.0.1", server.Port, timeout: TimeSpan.FromSeconds(2));

        Assert.Equal(ServerSyncStatus.Failed, result.Status);
    }

    [Fact]
    public async Task NtpClient_RejectsAlarmCondition_LeapIndicator3()
    {
        await using var server = new FakeNtpServer { Stratum = 1, LeapIndicator = 3 };

        var result = await NtpClient.GetTimeAsync("127.0.0.1", server.Port, timeout: TimeSpan.FromSeconds(2));

        Assert.Equal(ServerSyncStatus.Failed, result.Status);
    }

    [Fact]
    public async Task NtpClient_RejectsKissOfDeath_StratumZero()
    {
        await using var server = new FakeNtpServer { Stratum = 0, LeapIndicator = 0, ReferenceId = "RATE" };

        var result = await NtpClient.GetTimeAsync("127.0.0.1", server.Port, timeout: TimeSpan.FromSeconds(2));

        Assert.Equal(ServerSyncStatus.Failed, result.Status);
    }

    [Fact]
    public async Task NtpClient_RejectsReplyWithMismatchedOriginateTimestamp()
    {
        await using var server = new FakeNtpServer { Stratum = 1, LeapIndicator = 0, EchoOrigin = false };

        var result = await NtpClient.GetTimeAsync("127.0.0.1", server.Port, timeout: TimeSpan.FromSeconds(2));

        Assert.Equal(ServerSyncStatus.Failed, result.Status);
    }

    [Fact]
    public async Task NtpClient_AcceptsWellFormedReply()
    {
        await using var server = new FakeNtpServer { Stratum = 1, LeapIndicator = 0 };

        var result = await NtpClient.GetTimeAsync("127.0.0.1", server.Port, timeout: TimeSpan.FromSeconds(2));

        Assert.Equal(ServerSyncStatus.Good, result.Status);
        Assert.True(Math.Abs((result.TimeUtc - DateTimeOffset.UtcNow).TotalSeconds) < 5);
    }

    [Fact]
    public async Task TimeServer_ReportsUsableStratumWhenSynchronized()
    {
        var ntpPort = TestPorts.FreeUdp();
        var rfcPort = TestPorts.FreeTcpAndUdp();
        var now = DateTimeOffset.UtcNow;

        var host = new TimeServerHost(ntpPort, rfcPort, () => true, () => now, () => DateTimeOffset.UtcNow);
        host.Start();

        try
        {
            await Task.Delay(250);

            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Client.ReceiveTimeout = 3000;
            var request = new byte[48];
            request[0] = 0x1B; // LI=0, VN=3, Mode=3

            await udp.SendAsync(request, request.Length, new IPEndPoint(IPAddress.Loopback, ntpPort));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var received = await udp.ReceiveAsync(cts.Token);
            var reply = received.Buffer;

            Assert.Equal(48, reply.Length);
            Assert.Equal(0, reply[0] >> 6);      // LI=0: the server is synchronized
            Assert.True(reply[1] is >= 1 and <= 14, $"advertised stratum {reply[1]} is not a usable source");
        }
        finally
        {
            await host.DisposeAsync();
        }
    }

    // NOTE: the RFC 868-over-TCP fix (the timer now starts after ConnectAsync, so the TCP
    // handshake is no longer counted as network lag) has no unit test on purpose: on loopback
    // the handshake costs ~0 ms, so a test could not tell the fix apart from server think time.
    // Verifying it needs traffic control (netem/tc) on a real WAN path.
}
