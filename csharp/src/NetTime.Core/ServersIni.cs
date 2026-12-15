namespace NetTime.Core;

public sealed class ServersIniSection
{
    public string Name { get; init; } = "";
    public List<string> Hosts { get; } = new();
}

/// <summary>
/// Parser for the legacy Servers.ini list shipped with NetTime.  Sections are named
/// like [EU-Spain] and lines are bare host names (a host=value form is also accepted).
/// </summary>
public static class ServersIni
{
    public static string? FindDefaultPath()
    {
        var besideApp = Path.Combine(AppContext.BaseDirectory, "Servers.ini");
        if (File.Exists(besideApp))
            return besideApp;

        var inCwd = Path.Combine(Environment.CurrentDirectory, "Servers.ini");
        if (File.Exists(inCwd))
            return inCwd;

        return null;
    }

    public static List<ServersIniSection> Load(string path)
    {
        var sections = new List<ServersIniSection>();
        if (!File.Exists(path))
            return sections;

        ServersIniSection? current = null;
        foreach (var rawLine in File.ReadLines(path))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith(';') || line.StartsWith('#'))
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = new ServersIniSection { Name = line[1..^1].Trim() };
                sections.Add(current);
                continue;
            }

            if (current is null)
                continue;

            var host = line;
            var equals = line.IndexOf('=');
            if (equals >= 0)
            {
                var value = line[(equals + 1)..].Trim();
                host = value.Length > 0 ? value : line[..equals].Trim();
            }

            if (host.Length > 0)
                current.Hosts.Add(host);
        }

        return sections;
    }

    public static List<string> LoadAllHosts(string path)
    {
        return Load(path)
            .SelectMany(s => s.Hosts)
            .Where(h => !string.IsNullOrWhiteSpace(h))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
