using NetTime.Core;

namespace NetTime.Core.Tests;

public class ServersIniTests
{
    [Fact]
    public void ParsesSectionsAndBareHostNames()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nettime-servers-{Guid.NewGuid():N}.ini");
        File.WriteAllText(path, """
            ; comment
            [EU-Spain]
            time.example.es
            other.example.es
            [US-California]
            host=legacy.example.com
            """);

        try
        {
            var sections = ServersIni.Load(path);
            Assert.Equal(2, sections.Count);
            Assert.Equal("EU-Spain", sections[0].Name);
            Assert.Equal(new[] { "time.example.es", "other.example.es" }, sections[0].Hosts);
            Assert.Equal(new[] { "legacy.example.com" }, sections[1].Hosts);

            var hosts = ServersIni.LoadAllHosts(path);
            Assert.Equal(3, hosts.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
