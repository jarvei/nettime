using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetTime.Core;

/// <summary>
/// Persists the configuration as JSON under %ProgramData%\NetTime\nettime.json.
/// The legacy registry key is intentionally not used by the modern port.
/// </summary>
public sealed class ConfigStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string FilePath { get; }

    public ConfigStore(string? filePath = null)
    {
        FilePath = filePath ?? DefaultPath;
    }

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            NetTimeConstants.DataDirectoryName);

    public static string DefaultPath =>
        Path.Combine(DefaultDirectory, NetTimeConstants.ConfigFileName);

    public ServerConfig Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return ServerConfig.CreateDefault();

            var json = File.ReadAllText(FilePath);
            var config = JsonSerializer.Deserialize<ServerConfig>(json, JsonOptions);
            return (config ?? ServerConfig.CreateDefault()).Sanitized();
        }
        catch
        {
            return ServerConfig.CreateDefault();
        }
    }

    public void Save(ServerConfig config)
    {
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var json = JsonSerializer.Serialize(config.Sanitized(), JsonOptions);
        var temporary = FilePath + ".tmp";
        File.WriteAllText(temporary, json);
        File.Move(temporary, FilePath, overwrite: true);
    }

    public void Delete()
    {
        if (File.Exists(FilePath))
            File.Delete(FilePath);
    }
}
