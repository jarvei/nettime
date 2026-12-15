using System.Globalization;
using NetTime.Core;

namespace NetTime.Cli;

internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintHelp();
            return 0;
        }

        try
        {
            return args[0].ToLowerInvariant() switch
            {
                "query" or "q" => await QueryAsync(args[1..]),
                "autoconfig" or "auto" => await AutoConfigAsync(args[1..]),
                "sync" => await SyncAsync(args[1..]),
                "serve" => await ServeAsync(args[1..]),
                "version" or "--version" => PrintVersion(),
                _ => Unknown(args[0])
            };
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Cancelled.");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    private static int PrintVersion()
    {
        Console.WriteLine("NetTime 3.0.0 (C#/.NET port)");
        return 0;
    }

    private static int Unknown(string command)
    {
        Console.Error.WriteLine($"Unknown command: {command}");
        PrintHelp();
        return 2;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            NetTime 3.0.0 - network time synchronizer (C#/.NET port)

            Usage:
              nettime query <host> [--protocol ntp|rfc868-tcp|rfc868-udp] [--port N] [--timeout SEC]
              nettime autoconfig [--servers-ini PATH] [--no-broadcast] [--count N] [--concurrency N]
              nettime sync <host> [--protocol ...] [--port N] [--set] [--warn-adj SEC]
              nettime serve [--ntp-port 123] [--rfc868-port 37]

            query       Ask one server and print its time and net lag.
            autoconfig  Probe every host in Servers.ini (plus broadcast responders).
            sync        Query one server, show the difference, optionally set the clock.
            serve       Act as an NTP / RFC 868 time server using the local clock.
            """);
    }

    private static bool TryGetOption(string[] args, string name, out string? value)
    {
        value = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                continue;
            if (i + 1 < args.Length)
                value = args[i + 1];
            return true;
        }
        return false;
    }

    private static bool HasFlag(string[] args, string name) =>
        args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));

    private static string? FirstPositional(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                i++;
                continue;
            }
            return args[i];
        }
        return null;
    }

    private static bool TryParseProtocol(string? value, out TimeProtocol protocol)
    {
        protocol = TimeProtocol.Ntp;
        if (string.IsNullOrWhiteSpace(value))
            return true;

        switch (value.Trim().ToLowerInvariant())
        {
            case "ntp":
                protocol = TimeProtocol.Ntp;
                return true;
            case "rfc868-tcp":
            case "rfc868tcp":
            case "tcp":
                protocol = TimeProtocol.Rfc868Tcp;
                return true;
            case "rfc868-udp":
            case "rfc868udp":
            case "udp":
                protocol = TimeProtocol.Rfc868Udp;
                return true;
            default:
                return false;
        }
    }

    private static async Task<int> QueryAsync(string[] args)
    {
        var host = FirstPositional(args);
        if (string.IsNullOrWhiteSpace(host))
        {
            Console.Error.WriteLine("query: a host name is required.");
            return 2;
        }

        if (!TryParseProtocol(TryGetOption(args, "--protocol", out var protoText) ? protoText : null, out var protocol))
        {
            Console.Error.WriteLine("query: unknown protocol.");
            return 2;
        }

        var port = NetTimeConstants.NtpPort;
        if (TryGetOption(args, "--port", out var portText))
        {
            if (!int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out port) ||
                port is <= 0 or > 65535)
            {
                Console.Error.WriteLine("query: invalid port.");
                return 2;
            }
        }
        else
        {
            port = ServerConfig.DefaultPortForProtocol(protocol);
        }

        var timeout = TimeSpan.FromSeconds(10);
        if (TryGetOption(args, "--timeout", out var timeoutText))
        {
            if (!int.TryParse(timeoutText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) ||
                seconds <= 0)
            {
                Console.Error.WriteLine("query: invalid timeout.");
                return 2;
            }
            timeout = TimeSpan.FromSeconds(seconds);
        }

        var result = protocol switch
        {
            TimeProtocol.Ntp => await NtpClient.GetTimeAsync(host, port, timeout: timeout),
            TimeProtocol.Rfc868Tcp => await Rfc868Client.GetTimeAsync(host, port, udp: false, timeout: timeout),
            TimeProtocol.Rfc868Udp => await Rfc868Client.GetTimeAsync(host, port, udp: true, timeout: timeout),
            _ => TimeQueryResult.Failed
        };

        if (result.Status != ServerSyncStatus.Good)
        {
            Console.Error.WriteLine($"Could not get the time from {host}.");
            return 1;
        }

        var local = result.TimeUtc.ToLocalTime();
        var now = DateTimeOffset.Now;
        Console.WriteLine($"Host:       {host} ({protocol}, port {port})");
        Console.WriteLine($"Server:     {local:yyyy-MM-dd HH:mm:ss.fff zzz}");
        Console.WriteLine($"Local:      {now:yyyy-MM-dd HH:mm:ss.fff zzz}");
        Console.WriteLine($"Difference: {(local - now).TotalMilliseconds:+0;-0;0} ms");
        Console.WriteLine($"Net lag:    {result.NetLag.TotalMilliseconds:0} ms");
        return 0;
    }

    private static async Task<int> AutoConfigAsync(string[] args)
    {
        var iniPath = TryGetOption(args, "--servers-ini", out var path) ? path : ServersIni.FindDefaultPath();
        if (string.IsNullOrEmpty(iniPath) || !File.Exists(iniPath))
        {
            Console.Error.WriteLine("autoconfig: no Servers.ini found (use --servers-ini PATH).");
            return 2;
        }

        var includeBroadcast = !HasFlag(args, "--no-broadcast");
        var count = NetTimeConstants.MaxServers;
        if (TryGetOption(args, "--count", out var countText) &&
            int.TryParse(countText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedCount) &&
            parsedCount > 0)
        {
            count = parsedCount;
        }

        var concurrency = 64;
        if (TryGetOption(args, "--concurrency", out var concurrencyText) &&
            int.TryParse(concurrencyText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedConcurrency) &&
            parsedConcurrency > 0)
        {
            concurrency = parsedConcurrency;
        }

        var lastReported = -1;
        var progress = new Progress<ProbeProgress>(p =>
        {
            var percent = p.Total == 0 ? 100 : p.Checked * 100 / p.Total;
            var bucket = percent / 10;
            if (bucket == lastReported)
                return;
            lastReported = bucket;
            Console.Error.WriteLine($"Checked {p.Checked}/{p.Total} ({percent}%): {p.Good} good, {p.Bad} bad");
        });

        Console.Error.WriteLine($"Reading {iniPath}...");
        var data = await AutoConfig.FindAllAsync(iniPath, includeBroadcast, concurrency, progress, CancellationToken.None);
        var good = data.Where(d => d.Status == ServerSyncStatus.Good).ToList();
        if (good.Count == 0)
        {
            Console.Error.WriteLine("Could not connect to any servers.");
            return 1;
        }

        ServerSelector.NormalizeTimes(good);
        var selected = new List<ServerTimeData>();
        while (selected.Count < count && good.Count > 0)
        {
            var batch = ServerSelector.SelectServers(good, count - selected.Count);
            if (batch.Count == 0)
                break;
            selected.AddRange(batch);
        }

        foreach (var server in selected)
        {
            Console.WriteLine($"{server.Host}, netlag = {(int)server.NetLag.TotalMilliseconds} ms");
        }

        return selected.Count > 0 ? 0 : 1;
    }

    private static async Task<int> SyncAsync(string[] args)
    {
        var host = FirstPositional(args);
        if (string.IsNullOrWhiteSpace(host))
        {
            Console.Error.WriteLine("sync: a host name is required.");
            return 2;
        }

        if (!TryParseProtocol(TryGetOption(args, "--protocol", out var protoText) ? protoText : null, out var protocol))
        {
            Console.Error.WriteLine("sync: unknown protocol.");
            return 2;
        }

        var port = ServerConfig.DefaultPortForProtocol(protocol);
        if (TryGetOption(args, "--port", out var portText) &&
            int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedPort) &&
            parsedPort is > 0 and <= 65535)
        {
            port = parsedPort;
        }

        var warnAdj = 0;
        if (TryGetOption(args, "--warn-adj", out var warnText) &&
            int.TryParse(warnText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedWarn) &&
            parsedWarn >= 0)
        {
            warnAdj = parsedWarn;
        }

        var result = await TimeQuery.GetTimeFromServerAsync(
            new ServerDef { Hostname = host, Protocol = protocol, Port = port },
            CancellationToken.None);
        if (result.Status != ServerSyncStatus.Good)
        {
            Console.Error.WriteLine($"Could not get the time from {host}.");
            return 1;
        }

        var now = DateTimeOffset.UtcNow;
        var target = result.TimeUtc + (now - result.RetrievalTimeUtc);
        var difference = target - now;
        Console.WriteLine($"Server time (projected): {target.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff zzz}");
        Console.WriteLine($"Local time:             {now.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff zzz}");
        Console.WriteLine($"Difference:             {difference.TotalSeconds:+0.000;-0.000;0.000} s");

        if (warnAdj > 0 && Math.Abs(difference.TotalSeconds) >= warnAdj && !HasFlag(args, "--set"))
        {
            Console.Error.WriteLine($"Large adjustment ({Math.Abs(difference.TotalSeconds):0} s >= {warnAdj} s); not changing the clock without --set.");
            return 2;
        }

        if (!HasFlag(args, "--set"))
        {
            Console.WriteLine("Dry run (use --set to change the system clock).");
            return 0;
        }

        if (!SystemClock.TrySetSystemTimeUtc(target, out var error))
        {
            Console.Error.WriteLine($"Could not set the system clock: {error}");
            return 1;
        }

        Console.WriteLine("System clock updated.");
        return 0;
    }

    private static async Task<int> ServeAsync(string[] args)
    {
        var ntpPort = 123;
        var rfcPort = 37;
        if (TryGetOption(args, "--ntp-port", out var ntpText) &&
            int.TryParse(ntpText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) &&
            v is > 0 and <= 65535)
        {
            ntpPort = v;
        }
        if (TryGetOption(args, "--rfc868-port", out var rfcText) &&
            int.TryParse(rfcText, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) &&
            v is > 0 and <= 65535)
        {
            rfcPort = v;
        }

        var server = new TimeServerHost(
            ntpPort,
            rfcPort,
            () => true,
            () => DateTimeOffset.UtcNow,
            () => DateTimeOffset.UtcNow,
            message => Console.Error.WriteLine(message));
        server.Start();
        Console.WriteLine($"Serving time: NTP UDP {ntpPort}, RFC 868 TCP+UDP {rfcPort}. Press Ctrl+C to stop.");

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
        };

        try
        {
            await Task.Delay(Timeout.Infinite, cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }

        await server.DisposeAsync();
        return 0;
    }
}
