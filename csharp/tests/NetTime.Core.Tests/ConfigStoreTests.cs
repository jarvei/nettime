using NetTime.Core;

namespace NetTime.Core.Tests;

public class ConfigStoreTests
{
    [Fact]
    public void MissingConfigUsesRoaThenCloudflareDefaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nettime-config-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            var config = store.Load();

            Assert.Equal(5, config.Servers.Count);
            Assert.Equal("hora.roa.es", config.Servers[0].Hostname);
            Assert.Equal("minuto.roa.es", config.Servers[1].Hostname);
            Assert.Equal("time.cloudflare.com", config.Servers[2].Hostname);
            Assert.All(config.Servers, s => Assert.Equal(TimeProtocol.Ntp, s.Protocol));
            Assert.All(config.Servers, s => Assert.Equal(NetTimeConstants.NtpPort, s.Port));
            Assert.Equal(NetTimeConstants.DefaultSyncFreq, config.SyncFreq);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void ConfigRoundTripsAndEmptyServerListIsHonoured()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nettime-config-{Guid.NewGuid():N}.json");
        try
        {
            var store = new ConfigStore(path);
            var config = ServerConfig.CreateDefault();
            config.Servers.RemoveAt(0);
            config.SyncFreq = 900;
            config.Server = true;
            store.Save(config);

            var loaded = store.Load();
            Assert.Equal(4, loaded.Servers.Count);
            Assert.Equal("minuto.roa.es", loaded.Servers[0].Hostname);
            Assert.Equal(900, loaded.SyncFreq);
            Assert.True(loaded.Server);

            config.Servers.Clear();
            store.Save(config);
            Assert.Empty(store.Load().Servers);
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
