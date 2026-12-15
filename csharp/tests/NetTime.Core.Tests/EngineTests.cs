using System.Net;
using System.Net.Sockets;
using NetTime.Core;

namespace NetTime.Core.Tests;

public class EngineTests
{
    private static int GetFreeUdpPort()
    {
        using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
    }

    private static int GetFreeTcpUdpPort()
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
            return GetFreeTcpUdpPort();
        }
    }

    private static ServerConfig ConfigFor(int ntpPort, int retry = 600) => new()
    {
        SyncFreq = 600,
        Retry = retry,
        LostSync = 7500,
        WarnAdj = 0,
        Servers =
        {
            new ServerDef { Hostname = "127.0.0.1", Protocol = TimeProtocol.Ntp, Port = ntpPort }
        }
    };

    [Fact]
    public async Task EngineSyncsAgainstLocalServerAndReportsStatus()
    {
        var ntpPort = GetFreeUdpPort();
        var rfcPort = GetFreeTcpUdpPort();
        var reference = DateTimeOffset.UtcNow;

        await using var server = new TimeServerHost(
            ntpPort, rfcPort, () => true, () => reference, () => DateTimeOffset.UtcNow);
        server.Start();
        await Task.Delay(250);

        DateTimeOffset? setTarget = null;
        var engine = new SyncEngine(
            useMutex: false,
            haveLocalAddress: () => true,
            setSystemTime: target =>
            {
                setTarget = target;
                return (true, null);
            });
        engine.SetConfig(ConfigFor(ntpPort));

        engine.Start();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ok = await engine.UpdateNowAsync(cts.Token);
            Assert.True(ok);

            var status = engine.GetStatus();
            Assert.True(status.Active);
            Assert.True(status.Status.Synchronized);
            Assert.Equal(ServerSyncStatus.Good, status.Status.ServerStatus[0]);
            Assert.NotNull(status.LastUpdateTimeUtc);
            Assert.Null(status.LastError);
            Assert.NotNull(setTarget);
            Assert.True(Math.Abs((setTarget!.Value - DateTimeOffset.UtcNow).TotalSeconds) < 5);
        }
        finally
        {
            await engine.DisposeAsync();
        }
    }

    [Fact]
    public async Task EngineReportsClockPrivilegeFailureInsteadOfClaimingSync()
    {
        var ntpPort = GetFreeUdpPort();
        var rfcPort = GetFreeTcpUdpPort();
        var reference = DateTimeOffset.UtcNow;

        await using var server = new TimeServerHost(
            ntpPort, rfcPort, () => true, () => reference, () => DateTimeOffset.UtcNow);
        server.Start();
        await Task.Delay(250);

        var engine = new SyncEngine(
            useMutex: false,
            haveLocalAddress: () => true,
            setSystemTime: _ => (false, "Access denied"));
        engine.SetConfig(ConfigFor(ntpPort));

        engine.Start();
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var ok = await engine.UpdateNowAsync(cts.Token);
            Assert.False(ok);

            var status = engine.GetStatus();
            Assert.True(status.Active);
            Assert.False(status.Status.Synchronized);
            Assert.Equal(ServerSyncStatus.Good, status.Status.ServerStatus[0]);
            Assert.Equal("Access denied", status.LastError);
            Assert.Null(status.LastUpdateTimeUtc);
        }
        finally
        {
            await engine.DisposeAsync();
        }
    }
}
