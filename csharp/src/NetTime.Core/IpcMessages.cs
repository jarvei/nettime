using System.Text.Json;
using System.Text.Json.Serialization;

namespace NetTime.Core;

public static class IpcCommands
{
    public const string GetStatus = "getStatus";
    public const string SetConfig = "setConfig";
    public const string SetServer = "setServer";
    public const string UpdateNow = "updateNow";
    public const string KillEverything = "killEverything";
    public const string LargeAdjust = "largeAdjust";
    public const string LargeAdjustReply = "largeAdjustReply";
    public const string ExitNow = "exitNow";
}

public sealed class IpcMessage
{
    public string Type { get; set; } = "request";
    public string? Id { get; set; }
    public string? Command { get; set; }
    public ServerStatusBlock? Status { get; set; }
    public ServerConfig? Config { get; set; }
    public bool? BoolValue { get; set; }
    public bool? Accept { get; set; }
    public DateTimeOffset? ServerTimeUtc { get; set; }
    public DateTimeOffset? StationTimeUtc { get; set; }
    public string? Error { get; set; }
    public bool Ok { get; set; } = true;
}

public static class IpcJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string Serialize(IpcMessage message) => JsonSerializer.Serialize(message, Options);

    public static IpcMessage? Deserialize(string line)
    {
        try
        {
            return JsonSerializer.Deserialize<IpcMessage>(line, Options);
        }
        catch
        {
            return null;
        }
    }
}
