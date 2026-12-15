namespace NetTime.Core;

/// <summary>
/// Abstraction used by the tray GUI: either the Windows service over named pipes,
/// or an in-process SyncEngine used when the service is not running.
/// </summary>
public interface ISyncHost : IAsyncDisposable
{
    bool IsService { get; }
    Task<ServerStatusBlock> GetStatusAsync(CancellationToken cancellationToken = default);
    Task SetConfigAsync(ServerConfig config, CancellationToken cancellationToken = default);
    Task<bool> UpdateNowAsync(CancellationToken cancellationToken = default);
    Task<bool> KillEverythingAsync(CancellationToken cancellationToken = default);
    Func<DateTimeOffset, DateTimeOffset, Task<bool>>? LargeAdjustHandler { get; set; }
    event Action? ExitRequested;
}
