using System.Text.Json.Serialization;

namespace NetTime.Core;

public enum TimeProtocol
{
    Ntp = 0,
    Rfc868Tcp = 1,
    Rfc868Udp = 2
}

public enum ServerSyncStatus
{
    Good,
    Failed,
    Wrong,
    Unconfigured
}

public enum ServerDataSort
{
    ByTime,
    ByNetLag
}

public static class NetTimeConstants
{
    public const int MaxServers = 5;
    public const int MaxServerList = 1000;
    public const int NtpPort = 123;
    public const int Rfc868Port = 37;
    public const int DefaultSyncFreq = 600;
    public const int DefaultLostSync = 7500;
    public const int DefaultRetry = 600;
    public const int DefaultWarnAdj = 120;
    public const string ServiceName = "NetTimeSvc";
    public const string DisplayName = "NetTime Network Time Synchronizer";
    public const string PipeName = "NetTime.IPC";
    public const string DataDirectoryName = "NetTime";
    public const string ConfigFileName = "nettime.json";
    public const string RunRegistryValueName = "NetTime";
    public const string ServerMutexName = "Global\\NetTimeServer";
    public const string UiMutexName = "Global\\NetTimeUI";
}

public sealed class ServerDef
{
    public string Hostname { get; set; } = "";
    public TimeProtocol Protocol { get; set; } = TimeProtocol.Ntp;
    public int Port { get; set; } = NetTimeConstants.NtpPort;

    public ServerDef Clone() => new()
    {
        Hostname = Hostname,
        Protocol = Protocol,
        Port = Port
    };
}

public sealed class ServerConfig
{
    public List<ServerDef> Servers { get; set; } = new();
    public int SyncFreq { get; set; } = NetTimeConstants.DefaultSyncFreq;
    public int LostSync { get; set; } = NetTimeConstants.DefaultLostSync;
    public int WarnAdj { get; set; } = NetTimeConstants.DefaultWarnAdj;
    public int Retry { get; set; } = NetTimeConstants.DefaultRetry;
    public bool Server { get; set; }
    public bool LoadOnLogin { get; set; }
    public bool ServiceOnBoot { get; set; }

    [JsonIgnore]
    public int ServerCount => Servers.Count;

    public ServerDef? GetServer(int index) =>
        index >= 0 && index < Servers.Count ? Servers[index] : null;

    /// <summary>
    /// Default server list: Spanish stratum 1 servers from ROA (Real Observatorio
    /// de la Armada) first, then Cloudflare, Google and the Spanish NTP pool.
    /// </summary>
    public static List<ServerDef> CreateDefaultServers() => new()
    {
        new ServerDef { Hostname = "hora.roa.es", Protocol = TimeProtocol.Ntp, Port = NetTimeConstants.NtpPort },
        new ServerDef { Hostname = "minuto.roa.es", Protocol = TimeProtocol.Ntp, Port = NetTimeConstants.NtpPort },
        new ServerDef { Hostname = "time.cloudflare.com", Protocol = TimeProtocol.Ntp, Port = NetTimeConstants.NtpPort },
        new ServerDef { Hostname = "time.google.com", Protocol = TimeProtocol.Ntp, Port = NetTimeConstants.NtpPort },
        new ServerDef { Hostname = "es.pool.ntp.org", Protocol = TimeProtocol.Ntp, Port = NetTimeConstants.NtpPort }
    };

    public static ServerConfig CreateDefault() => new()
    {
        Servers = CreateDefaultServers(),
        SyncFreq = NetTimeConstants.DefaultSyncFreq,
        LostSync = NetTimeConstants.DefaultLostSync,
        WarnAdj = NetTimeConstants.DefaultWarnAdj,
        Retry = NetTimeConstants.DefaultRetry
    };

    public ServerConfig Clone() => new()
    {
        Servers = Servers.Select(s => s.Clone()).ToList(),
        SyncFreq = SyncFreq,
        LostSync = LostSync,
        WarnAdj = WarnAdj,
        Retry = Retry,
        Server = Server,
        LoadOnLogin = LoadOnLogin,
        ServiceOnBoot = ServiceOnBoot
    };

    public ServerConfig Sanitized()
    {
        var copy = Clone();
        copy.Servers = copy.Servers
            .Where(s => !string.IsNullOrWhiteSpace(s.Hostname))
            .Take(NetTimeConstants.MaxServers)
            .ToList();
        foreach (var server in copy.Servers)
        {
            server.Hostname = server.Hostname.Trim();
            if (!Enum.IsDefined(server.Protocol))
                server.Protocol = TimeProtocol.Ntp;
            if (server.Port is <= 0 or > 65535)
                server.Port = DefaultPortForProtocol(server.Protocol);
        }

        if (copy.SyncFreq < 1) copy.SyncFreq = NetTimeConstants.DefaultSyncFreq;
        if (copy.Retry < 1) copy.Retry = NetTimeConstants.DefaultRetry;
        if (copy.LostSync < 1) copy.LostSync = NetTimeConstants.DefaultLostSync;
        if (copy.WarnAdj < 0) copy.WarnAdj = 0;
        return copy;
    }

    public static int DefaultPortForProtocol(TimeProtocol protocol) =>
        protocol == TimeProtocol.Ntp ? NetTimeConstants.NtpPort : NetTimeConstants.Rfc868Port;
}

public sealed class SyncStatus
{
    public bool Synchronized { get; set; }
    public ServerSyncStatus[] ServerStatus { get; set; } = CreateUnconfiguredArray();

    public static ServerSyncStatus[] CreateUnconfiguredArray()
    {
        var values = new ServerSyncStatus[NetTimeConstants.MaxServers];
        Array.Fill(values, ServerSyncStatus.Unconfigured);
        return values;
    }

    public static SyncStatus CreateUnsynchronized() => new()
    {
        Synchronized = false,
        ServerStatus = CreateUnconfiguredArray()
    };

    public static SyncStatus CreateSynchronized() => new()
    {
        Synchronized = true,
        ServerStatus = CreateUnconfiguredArray()
    };

    public SyncStatus Clone() => new()
    {
        Synchronized = Synchronized,
        ServerStatus = (ServerSyncStatus[])ServerStatus.Clone()
    };

    public void EnsureShape()
    {
        var values = CreateUnconfiguredArray();
        var count = Math.Min(ServerStatus?.Length ?? 0, values.Length);
        for (var i = 0; i < count; i++)
            values[i] = ServerStatus![i];
        ServerStatus = values;
    }
}

public sealed class ServerStatusBlock
{
    public ServerConfig Config { get; set; } = new();
    public bool Server { get; set; }
    public bool Active { get; set; }
    public SyncStatus Status { get; set; } = SyncStatus.CreateUnsynchronized();
    public DateTimeOffset? LastUpdateTimeUtc { get; set; }
    public string? LastError { get; set; }

    public ServerStatusBlock Clone() => new()
    {
        Config = Config.Clone(),
        Server = Server,
        Active = Active,
        Status = Status.Clone(),
        LastUpdateTimeUtc = LastUpdateTimeUtc,
        LastError = LastError
    };
}
