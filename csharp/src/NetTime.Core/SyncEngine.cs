namespace NetTime.Core;

/// <summary>
/// Port of TNetTimeServer + TTimeThread + TTimeWatcher.  Runs the periodic
/// "query all servers, normalize, take median, set clock" loop.
/// </summary>
public sealed class SyncEngine : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly bool _useMutex;
    private readonly string _mutexName;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<bool> _haveLocalAddress;
    private readonly Func<DateTimeOffset, (bool Success, string? Error)> _setSystemTime;
    private Action<string>? _log;
    private string? _lastError;

    private Task? _syncLoop;
    private Task? _watchLoop;
    private ServerConfig _config = new();
    private bool _serverMode;
    private bool _active;
    private DateTimeOffset _lastAttemptUtc = default;
    private SyncStatus _lastAttemptStatus = SyncStatus.CreateUnsynchronized();
    private SyncStatus _lastSuccessStatus = SyncStatus.CreateUnsynchronized();
    private DateTimeOffset _lastSuccessUtc = default;
    private DateTimeOffset? _lastUpdateTimeUtc;
    private TaskCompletionSource<bool>? _updateNowCompletion;
    private bool _updateNowRequested;
    private TimeServerHost? _timeServer;
    private bool _exitRequested;
    private int _killSignaled;
    private Mutex? _serverMutex;
    private bool _lastHaveAddress;
    private int _disposeOnce;
    private int _serverMutexThreadId;

    private bool _watchSynchronized;
    private DateTimeOffset _watchSuccessUtc;

    public event Action? ExitRequested;
    public event Action? StateChanged;

    public Action<string>? Log
    {
        get => _log;
        init => _log = value;
    }

    public Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<bool>>? LargeAdjustHandler { get; set; }

    public SyncEngine(
        bool useMutex = true,
        string? mutexName = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<bool>? haveLocalAddress = null,
        Action<string>? log = null,
        Func<DateTimeOffset, (bool Success, string? Error)>? setSystemTime = null)
    {
        _useMutex = useMutex;
        _mutexName = mutexName ?? (OperatingSystem.IsWindows()
            ? NetTimeConstants.ServerMutexName
            : "NetTimeServer");
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _haveLocalAddress = haveLocalAddress ?? NetworkUtil.HaveLocalAddress;
        _log = log;
        _setSystemTime = setSystemTime ?? (target =>
            SystemClock.TrySetSystemTimeUtc(target, out var error) ? (true, null) : (false, error));
    }

    public void Start()
    {
        lock (_gate)
        {
            if (_active)
                return;

            if (_useMutex)
            {
                var mutex = new Mutex(initiallyOwned: true, name: _mutexName, out var createdNew);
                if (!createdNew)
                {
                    mutex.Dispose();
                    throw new InvalidOperationException("Another NetTime server is already running.");
                }
                _serverMutex = mutex;
                _serverMutexThreadId = Environment.CurrentManagedThreadId;
            }

            _active = true;
            _lastHaveAddress = _haveLocalAddress();
            _watchSynchronized = ComputeSynchronizedLocked();
            _watchSuccessUtc = _lastSuccessUtc;
            UpdateTimeServerLocked();

            _syncLoop = Task.Run(() => SyncLoopAsync(_cts.Token));
            _watchLoop = Task.Run(() => WatchLoopAsync(_cts.Token));
        }
    }

    public ServerStatusBlock GetStatus()
    {
        lock (_gate)
        {
            var status = new SyncStatus
            {
                Synchronized = ComputeSynchronizedLocked(),
                ServerStatus = (ServerSyncStatus[])_lastAttemptStatus.ServerStatus.Clone()
            };
            status.EnsureShape();

            return new ServerStatusBlock
            {
                Config = _config.Clone(),
                Server = _serverMode,
                Active = _active,
                Status = status,
                LastUpdateTimeUtc = _lastUpdateTimeUtc,
                LastError = _lastError
            };
        }
    }

    public ServerConfig GetConfig()
    {
        lock (_gate)
            return _config.Clone();
    }

    public void SetConfig(ServerConfig config)
    {
        config = config.Sanitized();
        lock (_gate)
        {
            _config = config;
            _serverMode = config.Server;
            UpdateTimeServerLocked();
        }
        StateChanged?.Invoke();
    }

    public void SetServer(bool server)
    {
        lock (_gate)
        {
            _serverMode = server;
            _config.Server = server;
            UpdateTimeServerLocked();
        }
        StateChanged?.Invoke();
    }

    public void ForceUpdate()
    {
        // Kept for API parity: the original implementation was a no-op.
    }

    public async Task<bool> UpdateNowAsync(CancellationToken cancellationToken = default)
    {
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (!_active)
                return false;
            _updateNowCompletion?.TrySetResult(false);
            _updateNowCompletion = completion;
            _updateNowRequested = true;
        }

        try
        {
            return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    public Task<bool> KillEverythingAsync()
    {
        lock (_gate)
        {
            _exitRequested = true;
            _updateNowRequested = false;
            _updateNowCompletion?.TrySetResult(false);
            _updateNowCompletion = null;
        }

        if (Interlocked.Exchange(ref _killSignaled, 1) == 0)
            ExitRequested?.Invoke();

        return Task.FromResult(true);
    }

    private bool ComputeSynchronizedLocked()
    {
        if (!_lastSuccessStatus.Synchronized || _lastSuccessUtc == default)
            return false;
        return (_utcNow() - _lastSuccessUtc).TotalSeconds <= _config.LostSync;
    }

    private bool IsSynchronizedNow()
    {
        lock (_gate)
            return ComputeSynchronizedLocked();
    }

    private void UpdateTimeServerLocked()
    {
        if (_config.Server)
        {
            if (_timeServer is null)
            {
                var host = new TimeServerHost(
                    NetTimeConstants.NtpPort,
                    NetTimeConstants.Rfc868Port,
                    IsSynchronizedNow,
                    () => _lastSuccessUtc == default ? _utcNow() : _lastSuccessUtc,
                    _utcNow,
                    message => _log?.Invoke(message));
                _timeServer = host;
                host.Start();
            }
        }
        else if (_timeServer is not null)
        {
            var old = _timeServer;
            _timeServer = null;
            _ = old.DisposeAsync();
        }
    }

    private async Task SyncLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                TaskCompletionSource<bool>? updateCompletion = null;
                var attempted = false;

                try
                {
                    ServerConfig snapshot;
                    bool attemptDue;

                    lock (_gate)
                    {
                        if (_exitRequested)
                            break;

                        var now = _utcNow();
                        var synchronized = ComputeSynchronizedLocked();
                        var interval = synchronized ? _config.SyncFreq : _config.Retry;
                        var reference = synchronized ? _lastSuccessUtc : _lastAttemptUtc;
                        attemptDue = _updateNowRequested || reference == default ||
                                     (now - reference).TotalSeconds >= interval;

                        if (attemptDue)
                        {
                            _updateNowRequested = false;
                            updateCompletion = _updateNowCompletion;
                            _updateNowCompletion = null;
                            snapshot = _config.Clone();
                        }
                        else
                        {
                            snapshot = _config.Clone();
                        }
                    }

                    if (attemptDue)
                    {
                        attempted = true;
                        var attemptTime = _utcNow();
                        var result = await ServerSelector.FigureBestKnownTimeAsync(
                            snapshot.Servers,
                            cancellationToken,
                            _haveLocalAddress).ConfigureAwait(false);

                        if (result.Status.Synchronized)
                        {
                            var now = _utcNow();
                            var accept = true;
                            if (snapshot.WarnAdj > 0 &&
                                TimeConversion.SecondsApart(now, result.TimeUtc).TotalSeconds >= snapshot.WarnAdj)
                            {
                                var handler = LargeAdjustHandler;
                                if (handler is not null)
                                {
                                    try
                                    {
                                        accept = await handler(result.TimeUtc, now, cancellationToken).ConfigureAwait(false);
                                    }
                                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                                    {
                                        throw;
                                    }
                                    catch
                                    {
                                        accept = false;
                                    }
                                }
                            }

                            if (!accept)
                            {
                                lock (_gate)
                                {
                                    _lastAttemptStatus = result.Status.Clone();
                                    _lastAttemptUtc = attemptTime;
                                    _updateNowRequested = false;
                                    _updateNowCompletion?.TrySetResult(false);
                                    _updateNowCompletion = null;
                                }
                                updateCompletion?.TrySetResult(false);
                                updateCompletion = null;
                                await KillEverythingAsync().ConfigureAwait(false);
                                return;
                            }

                            var elapsed = _utcNow() - result.RetrievalTimeUtc;
                            var target = result.TimeUtc + elapsed;
                            var (setOk, setError) = _setSystemTime(target);
                            if (!setOk)
                            {
                                _log?.Invoke($"Could not set the system clock: {setError}");
                                var failedAt = _utcNow();
                                lock (_gate)
                                {
                                    _lastAttemptStatus = result.Status.Clone();
                                    _lastAttemptStatus.Synchronized = false;
                                    _lastAttemptUtc = failedAt;
                                    _lastSuccessStatus.Synchronized = false;
                                    _lastError = setError;
                                }
                                updateCompletion?.TrySetResult(false);
                                updateCompletion = null;
                                StateChanged?.Invoke();
                            }
                            else
                            {
                                var successTime = _utcNow();
                                _log?.Invoke($"Reloj ajustado a {target.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff zzz} " +
                                             $"(antes {attemptTime.ToLocalTime():yyyy-MM-dd HH:mm:ss.fff zzz}, " +
                                             $"desvio {TimeConversion.SecondsApart(attemptTime, target).TotalSeconds:+0.000;-0.000;0.000} s)");
                                lock (_gate)
                                {
                                    _lastAttemptStatus = result.Status.Clone();
                                    _lastAttemptUtc = successTime;
                                    _lastSuccessStatus = result.Status.Clone();
                                    _lastSuccessUtc = successTime;
                                    _lastUpdateTimeUtc = successTime;
                                    _lastError = null;
                                }
                                updateCompletion?.TrySetResult(true);
                                updateCompletion = null;
                                StateChanged?.Invoke();
                            }
                        }
                        else
                        {
                            lock (_gate)
                            {
                                _lastAttemptStatus = result.Status.Clone();
                                _lastAttemptUtc = attemptTime;
                            }
                            updateCompletion?.TrySetResult(false);
                            updateCompletion = null;
                            StateChanged?.Invoke();
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    updateCompletion?.TrySetResult(false);
                    break;
                }
                catch (Exception ex)
                {
                    _log?.Invoke($"Synchronization error: {ex}");
                    updateCompletion?.TrySetResult(false);
                    updateCompletion = null;
                    lock (_gate)
                    {
                        if (attempted)
                        {
                            _lastAttemptUtc = _utcNow();
                            _lastAttemptStatus.Synchronized = false;
                        }
                    }
                }

                try
                {
                    await Task.Delay(200, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                var haveAddress = _haveLocalAddress();
                if (haveAddress && !_lastHaveAddress)
                {
                    lock (_gate)
                        _updateNowRequested = true;
                }
                _lastHaveAddress = haveAddress;
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    private async Task WatchLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                bool synchronized;
                DateTimeOffset successUtc;
                lock (_gate)
                {
                    synchronized = ComputeSynchronizedLocked();
                    successUtc = _lastSuccessUtc;
                }

                if (synchronized != _watchSynchronized || successUtc != _watchSuccessUtc)
                {
                    _watchSynchronized = synchronized;
                    _watchSuccessUtc = successUtc;
                    StateChanged?.Invoke();
                }

                try
                {
                    await Task.Delay(500, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeOnce, 1) != 0)
            return; // already disposed: IAsyncDisposable must tolerate a second call

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // cancelled by a racing caller
        }

        lock (_gate)
        {
            _active = false;
            _updateNowRequested = false;
            _updateNowCompletion?.TrySetResult(false);
            _updateNowCompletion = null;
        }

        TimeServerHost? timeServer;
        lock (_gate)
        {
            timeServer = _timeServer;
            _timeServer = null;
        }
        if (timeServer is not null)
        {
            try
            {
                await timeServer.DisposeAsync().ConfigureAwait(false);
            }
            catch
            {
                // Ignore server shutdown errors.
            }
        }

        if (_syncLoop is not null)
        {
            try
            {
                await _syncLoop.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown timeout.
            }
        }

        if (_watchLoop is not null)
        {
            try
            {
                await _watchLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown timeout.
            }
        }

        if (_serverMutex is not null)
        {
            // A mutex can only be released by the thread that acquired it; from any other
            // thread the call throws and the mutex stays owned until the process exits.
            if (_serverMutexThreadId == Environment.CurrentManagedThreadId)
            {
                try { _serverMutex.ReleaseMutex(); } catch { }
            }
            try { _serverMutex.Dispose(); } catch { }
            _serverMutex = null;
        }

        _cts.Dispose();
    }
}
