using NetTime.Core;

namespace NetTime.Core.Tests;

/// <summary>
/// Lifecycle regressions: a second "update now" request used to be swallowed while a
/// synchronization was in flight (the UI then waited a full SyncFreq), and DisposeAsync
/// threw ObjectDisposedException when called twice.
/// </summary>
public class EngineLifecycleTests
{
    [Fact]
    public async Task SyncEngine_SecondUpdateNowIsNotDroppedWhileSyncInFlight()
    {
        await using var server = new FakeNtpServer
        {
            Stratum = 1,
            LeapIndicator = 0,
            Delay = TimeSpan.FromMilliseconds(1200)   // keeps an attempt in flight long enough
        };

        var config = new ServerConfig
        {
            Servers = new List<ServerDef>
            {
                new() { Hostname = "127.0.0.1", Protocol = TimeProtocol.Ntp, Port = server.Port }
            },
            SyncFreq = 3600,
            Retry = 3600,
            WarnAdj = 0
        };

        await using var engine = new SyncEngine(
            useMutex: false,
            haveLocalAddress: () => true,
            setSystemTime: _ => (true, null));   // never touches the real clock
        engine.SetConfig(config);
        engine.Start();

        await Task.Delay(200);
        var first = engine.UpdateNowAsync(CancellationToken.None);
        await Task.Delay(300);
        var second = engine.UpdateNowAsync(new CancellationTokenSource(TimeSpan.FromSeconds(8)).Token);

        Assert.True(await second, "the second UpdateNow must trigger its own synchronization");
        await first.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task SyncEngine_DisposeIsIdempotent()
    {
        var engine = new SyncEngine(
            useMutex: false,
            haveLocalAddress: () => true,
            setSystemTime: _ => (true, null));
        engine.SetConfig(new ServerConfig { Servers = new List<ServerDef>() });
        engine.Start();

        await engine.DisposeAsync();
        await engine.DisposeAsync();   // must not throw
    }
}
