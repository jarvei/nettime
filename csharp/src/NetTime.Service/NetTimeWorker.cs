using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NetTime.Core;

namespace NetTime.Service;

public sealed class NetTimeWorker : BackgroundService
{
    private readonly SyncEngine _engine;
    private readonly ConfigStore _store;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<NetTimeWorker> _logger;
    private IpcServer? _ipc;
    private CompetingTimeServiceGuard? _guard;

    public NetTimeWorker(
        SyncEngine engine,
        ConfigStore store,
        IHostApplicationLifetime lifetime,
        ILogger<NetTimeWorker> logger)
    {
        _engine = engine;
        _store = store;
        _lifetime = lifetime;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            _engine.Start();
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "NetTime cannot start: {Message}", ex.Message);
            throw;
        }

        _engine.LargeAdjustHandler = HandleLargeAdjustAsync;
        _engine.ExitRequested += OnEngineExit;

        _guard = new CompetingTimeServiceGuard(
            log: message => _logger.LogWarning("{Message}", message));
        _guard.Start();

        _ipc = new IpcServer(NetTimeConstants.PipeName, HandleRequestAsync);
        _ipc.Log += message => _logger.LogWarning("{Message}", message);
        _ipc.Start();

        _logger.LogInformation("NetTime service started; listening on pipe {Pipe}.", NetTimeConstants.PipeName);

        try
        {
            await Task.Delay(Timeout.Infinite, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("NetTime service stopping.");
        _engine.ExitRequested -= OnEngineExit;

        var guard = _guard;
        _guard = null;
        if (guard is not null)
        {
            try
            {
                await guard.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown errors.
            }
        }

        var ipc = _ipc;
        _ipc = null;
        if (ipc is not null)
        {
            try
            {
                await ipc.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore IPC shutdown errors.
            }
        }

        try
        {
            await _engine.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
            // Ignore engine shutdown errors.
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private void OnEngineExit()
    {
        _logger.LogInformation("NetTime shutdown requested by the sync engine.");
        _ = Task.Run(async () =>
        {
            var ipc = _ipc;
            if (ipc is not null)
            {
                try
                {
                    await ipc.BroadcastAsync(new IpcMessage
                    {
                        Type = "event",
                        Command = IpcCommands.ExitNow
                    }).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore.
                }
            }

            _lifetime.StopApplication();
        });
    }

    private async Task<bool> HandleLargeAdjustAsync(
        DateTimeOffset serverTime,
        DateTimeOffset stationTime,
        CancellationToken cancellationToken)
    {
        var ipc = _ipc;
        if (ipc is null)
            return true;

        var reply = await ipc.AskClientAsync(new IpcMessage
        {
            Type = "event",
            Command = IpcCommands.LargeAdjust,
            ServerTimeUtc = serverTime,
            StationTimeUtc = stationTime
        }, cancellationToken).ConfigureAwait(false);

        // No GUI connected (or it disconnected): behave like the original when no
        // client is running and accept the adjustment.
        if (reply is null)
            return true;

        return reply.Accept ?? true;
    }

    private async Task<IpcMessage> HandleRequestAsync(IpcMessage message, CancellationToken cancellationToken)
    {
        switch (message.Command)
        {
            case IpcCommands.GetStatus:
                return new IpcMessage
                {
                    Ok = true,
                    Status = _engine.GetStatus()
                };

            case IpcCommands.SetConfig:
            {
                var config = (message.Config ?? new ServerConfig()).Sanitized();
                _engine.SetConfig(config);
                _store.Save(config);
                return new IpcMessage { Ok = true };
            }

            case IpcCommands.SetServer:
            {
                var server = message.BoolValue ?? false;
                _engine.SetServer(server);
                var current = _engine.GetConfig();
                current.Server = server;
                _store.Save(current);
                return new IpcMessage { Ok = true };
            }

            case IpcCommands.UpdateNow:
            {
                var ok = await _engine.UpdateNowAsync(cancellationToken).ConfigureAwait(false);
                return new IpcMessage { Ok = true, BoolValue = ok };
            }

            case IpcCommands.KillEverything:
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(250).ConfigureAwait(false);
                    await _engine.KillEverythingAsync().ConfigureAwait(false);
                });
                return new IpcMessage { Ok = true };
            }

            default:
                return new IpcMessage
                {
                    Ok = false,
                    Error = "Unknown command: " + message.Command
                };
        }
    }
}
