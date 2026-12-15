namespace NetTime.Core;

/// <summary>Hosts the sync engine in the GUI process when the service is not running.</summary>
public sealed class InProcessSyncHost : ISyncHost
{
    private readonly SyncEngine _engine;
    private readonly ConfigStore? _store;

    public InProcessSyncHost(SyncEngine engine, ConfigStore? store = null)
    {
        _engine = engine;
        _store = store;
        _engine.ExitRequested += OnEngineExit;
    }

    public bool IsService => false;

    public Func<DateTimeOffset, DateTimeOffset, Task<bool>>? LargeAdjustHandler
    {
        get => _engine.LargeAdjustHandler is null
            ? null
            : (serverTime, stationTime) => _engine.LargeAdjustHandler(serverTime, stationTime, CancellationToken.None);
        set => _engine.LargeAdjustHandler = value is null
            ? null
            : (serverTime, stationTime, _) => value(serverTime, stationTime);
    }

    public event Action? ExitRequested;

    private void OnEngineExit() => ExitRequested?.Invoke();

    public Task<ServerStatusBlock> GetStatusAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(_engine.GetStatus());

    public Task SetConfigAsync(ServerConfig config, CancellationToken cancellationToken = default)
    {
        _engine.SetConfig(config);
        _store?.Save(config);
        return Task.CompletedTask;
    }

    public Task<bool> UpdateNowAsync(CancellationToken cancellationToken = default) =>
        _engine.UpdateNowAsync(cancellationToken);

    public Task<bool> KillEverythingAsync(CancellationToken cancellationToken = default) =>
        _engine.KillEverythingAsync();

    public async ValueTask DisposeAsync()
    {
        _engine.ExitRequested -= OnEngineExit;
        await _engine.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>Client for the NetTime Windows service over the named pipe.</summary>
public sealed class PipeSyncHost : ISyncHost
{
    private readonly IpcClient _client;

    public PipeSyncHost(string pipeName = NetTimeConstants.PipeName)
    {
        _client = new IpcClient(pipeName);
        _client.EventHandler = HandleEventAsync;
        _client.Disconnected += OnDisconnected;
    }

    public bool IsService => true;
    public bool IsConnected => _client.IsConnected;
    public event Action? ExitRequested;
    public event Action? Disconnected;
    public Func<DateTimeOffset, DateTimeOffset, Task<bool>>? LargeAdjustHandler { get; set; }

    public Task<bool> TryConnectAsync(TimeSpan timeout, CancellationToken cancellationToken = default) =>
        _client.ConnectAsync((int)timeout.TotalMilliseconds, cancellationToken);

    private async Task<IpcMessage?> HandleEventAsync(IpcMessage message, CancellationToken cancellationToken)
    {
        if (message.Command == IpcCommands.ExitNow)
        {
            ExitRequested?.Invoke();
            return null;
        }

        if (message.Command == IpcCommands.LargeAdjust)
        {
            var handler = LargeAdjustHandler;
            var accept = true;
            if (handler is not null)
            {
                try
                {
                    accept = await handler(
                        message.ServerTimeUtc ?? default,
                        message.StationTimeUtc ?? default).ConfigureAwait(false);
                }
                catch
                {
                    accept = false;
                }
            }
            return new IpcMessage { Accept = accept };
        }

        return null;
    }

    private void OnDisconnected() => Disconnected?.Invoke();

    public async Task<ServerStatusBlock> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var response = await _client.SendRequestAsync(
            new IpcMessage { Command = IpcCommands.GetStatus }, timeout.Token).ConfigureAwait(false);
        if (!response.Ok)
            throw new IOException(response.Error ?? "NetTime service error.");
        return response.Status ?? throw new IOException("The NetTime service returned no status.");
    }

    public async Task SetConfigAsync(ServerConfig config, CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var response = await _client.SendRequestAsync(
            new IpcMessage { Command = IpcCommands.SetConfig, Config = config }, timeout.Token).ConfigureAwait(false);
        if (!response.Ok)
            throw new IOException(response.Error ?? "NetTime service error.");
    }

    public async Task<bool> UpdateNowAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        var response = await _client.SendRequestAsync(
            new IpcMessage { Command = IpcCommands.UpdateNow }, timeout.Token).ConfigureAwait(false);
        if (!response.Ok)
            throw new IOException(response.Error ?? "NetTime service error.");
        return response.BoolValue ?? false;
    }

    public async Task<bool> KillEverythingAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        var response = await _client.SendRequestAsync(
            new IpcMessage { Command = IpcCommands.KillEverything }, timeout.Token).ConfigureAwait(false);
        return response.Ok;
    }

    public async ValueTask DisposeAsync()
    {
        _client.Disconnected -= OnDisconnected;
        _client.EventHandler = null;
        await _client.DisposeAsync().ConfigureAwait(false);
    }
}
