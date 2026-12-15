using NetTime.Core;

namespace NetTime.Core.Tests;

public class CompetingTimeServicesTests
{
    [Theory]
    [InlineData("w32time", "Windows Time", true)]
    [InlineData("w32time", "Hora de Windows", true)]
    [InlineData("vmictimesync", "Hyper-V Time Synchronization Service", true)]
    [InlineData("CustomSvc", "Clock Synchronization Agent", true)]
    [InlineData("CustomSvc", "Sincronización de hora del sistema", true)]
    [InlineData("chronyd", "chronyd", true)]
    [InlineData("TimeBrokerSvc", "Time Broker", false)]
    [InlineData("SomeSvc", "Time Broker", false)]
    [InlineData("tzautoupdate", "Auto Time Zone Updater", false)]
    [InlineData("SomeSvc", "Servicio de zona horaria", false)]
    [InlineData("NetTimeSvc", "NetTime Network Time Synchronizer", false)]
    [InlineData("Unrelated", "Print Spooler", false)]
    public void DetectionMatchesDedicatedTimeServicesOnly(string name, string display, bool expected)
    {
        Assert.Equal(expected, CompetingTimeServices.IsCompetingService(name, display));
    }

    [Fact]
    public void DisabledServiceStateRoundTrips()
    {
        var path = Path.Combine(Path.GetTempPath(), $"nettime-disabled-{Guid.NewGuid():N}.json");
        try
        {
            var state = new DisabledServiceState();
            state.Services.Add(new DisabledServiceRecord
            {
                Name = "w32time",
                DisplayName = "Windows Time",
                OriginalStartType = 3
            });
            state.Save(path);

            var loaded = DisabledServiceState.Load(path);
            var record = Assert.Single(loaded.Services);
            Assert.Equal("w32time", record.Name);
            Assert.Equal("Windows Time", record.DisplayName);
            Assert.Equal(3u, record.OriginalStartType);
            Assert.NotNull(loaded.Find("W32TIME"));
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
