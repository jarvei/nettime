using System.Net;
using System.Net.Sockets;
using NetTime.Core;

namespace NetTime.Core.Tests;

public class IntegrationTests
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

    [Fact]
    public async Task NtpAndRfc868ClientsWorkAgainstBuiltInServer()
    {
        var ntpPort = GetFreeUdpPort();
        var rfcPort = GetFreeTcpUdpPort();
        var now = DateTimeOffset.UtcNow;

        var server = new TimeServerHost(ntpPort, rfcPort, () => true, () => now, () => DateTimeOffset.UtcNow);
        server.Start();

        try
        {
            await Task.Delay(250);

            var ntp = await NtpClient.GetTimeAsync("127.0.0.1", ntpPort, timeout: TimeSpan.FromSeconds(2));
            Assert.Equal(ServerSyncStatus.Good, ntp.Status);
            Assert.True(Math.Abs((ntp.TimeUtc - DateTimeOffset.UtcNow).TotalSeconds) < 5);

            var rfcTcp = await Rfc868Client.GetTimeAsync("127.0.0.1", rfcPort, udp: false, timeout: TimeSpan.FromSeconds(2));
            Assert.Equal(ServerSyncStatus.Good, rfcTcp.Status);
            Assert.True(Math.Abs((rfcTcp.TimeUtc - DateTimeOffset.UtcNow).TotalSeconds) < 5);

            var rfcUdp = await Rfc868Client.GetTimeAsync("127.0.0.1", rfcPort, udp: true, timeout: TimeSpan.FromSeconds(2));
            Assert.Equal(ServerSyncStatus.Good, rfcUdp.Status);
            Assert.True(Math.Abs((rfcUdp.TimeUtc - DateTimeOffset.UtcNow).TotalSeconds) < 5);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task FigureBestKnownTimeUsesMedianAndReportsAllStatuses()
    {
        var ntpPort = GetFreeUdpPort();
        var rfcPort = GetFreeTcpUdpPort();
        var now = DateTimeOffset.UtcNow;

        var server = new TimeServerHost(ntpPort, rfcPort, () => true, () => now, () => DateTimeOffset.UtcNow);
        server.Start();

        try
        {
            await Task.Delay(250);

            var servers = new[]
            {
                new ServerDef { Hostname = "127.0.0.1", Protocol = TimeProtocol.Ntp, Port = ntpPort }
            };

            var result = await ServerSelector.FigureBestKnownTimeAsync(servers, haveLocalAddress: () => true);

            Assert.True(result.Status.Synchronized);
            Assert.Equal(ServerSyncStatus.Good, result.Status.ServerStatus[0]);
            Assert.Equal(ServerSyncStatus.Unconfigured, result.Status.ServerStatus[1]);
            var projected = result.TimeUtc + (DateTimeOffset.UtcNow - result.RetrievalTimeUtc);
            Assert.True(Math.Abs((projected - DateTimeOffset.UtcNow).TotalSeconds) < 5);
        }
        finally
        {
            await server.DisposeAsync();
        }
    }

    [Fact]
    public async Task IpcRequestAndEventRoundTrip()
    {
        var pipe = "NetTime.Test." + Guid.NewGuid().ToString("N");
        var sample = new ServerStatusBlock
        {
            Active = true,
            Status = SyncStatus.CreateSynchronized(),
            LastUpdateTimeUtc = DateTimeOffset.UtcNow,
            Config = new ServerConfig()
        };

        await using var server = new IpcServer(pipe, (message, _) =>
            Task.FromResult(message.Command switch
            {
                IpcCommands.GetStatus => new IpcMessage { Ok = true, Status = sample },
                IpcCommands.SetConfig => new IpcMessage { Ok = true },
                _ => new IpcMessage { Ok = false, Error = "unknown command" }
            }));
        server.Start();

        await using var client = new IpcClient(pipe);
        Assert.True(await client.ConnectAsync(1000));

        var response = await client.SendRequestAsync(new IpcMessage { Command = IpcCommands.GetStatus }, CancellationToken.None);
        Assert.True(response.Ok);
        Assert.NotNull(response.Status);
        Assert.True(response.Status!.Active);

        await Task.Delay(100);
        IpcMessage? observed = null;
        client.EventHandler = (message, _) =>
        {
            observed = message;
            return Task.FromResult<IpcMessage?>(new IpcMessage { Accept = false });
        };

        var ask = server.AskClientAsync(
            new IpcMessage
            {
                Command = IpcCommands.LargeAdjust,
                ServerTimeUtc = sample.LastUpdateTimeUtc,
                StationTimeUtc = DateTimeOffset.UtcNow
            },
            CancellationToken.None);

        var reply = await ask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.NotNull(reply);
        Assert.False(reply!.Accept);
        Assert.NotNull(observed);
        Assert.Equal(IpcCommands.LargeAdjust, observed!.Command);
    }
}
