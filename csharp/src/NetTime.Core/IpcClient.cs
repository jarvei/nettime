using System.Globalization;
using System.IO.Pipes;
using System.Text;

namespace NetTime.Core;

public sealed class IpcClient : IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly Dictionary<string, TaskCompletionSource<IpcMessage>> _pending = new();
    private readonly object _pendingLock = new();
    private NamedPipeClientStream? _pipe;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _readCts;
    private Task? _readLoop;
    private long _nextId;
    private int _disconnectSignaled;

    public IpcClient(string pipeName = NetTimeConstants.PipeName)
    {
        _pipeName = pipeName;
    }

    public bool IsConnected => _pipe is { IsConnected: true };

    public Func<IpcMessage, CancellationToken, Task<IpcMessage?>>? EventHandler { get; set; }

    public event Action? Disconnected;
    public event Action<string>? Log;

    public async Task<bool> ConnectAsync(int timeoutMs = 500, CancellationToken cancellationToken = default)
    {
        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (IsConnected)
                return true;

            DisposeConnection();

            var pipe = new NamedPipeClientStream(".", _pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            try
            {
                await pipe.ConnectAsync(timeoutMs, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                pipe.Dispose();
                return false;
            }

            _pipe = pipe;
            _reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
            _writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
            _readCts = new CancellationTokenSource();
            Interlocked.Exchange(ref _disconnectSignaled, 0);

            var token = _readCts.Token;
            _readLoop = Task.Run(() => ReadLoopAsync(token));
            return true;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async Task<bool> EnsureConnectedAsync(CancellationToken cancellationToken)
    {
        if (IsConnected)
            return true;
        return await ConnectAsync(300, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IpcMessage> SendRequestAsync(IpcMessage request, CancellationToken cancellationToken = default)
    {
        if (!await EnsureConnectedAsync(cancellationToken).ConfigureAwait(false))
            throw new IOException("The NetTime service is not running.");

        var id = Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture);
        request.Type = "request";
        request.Id = id;

        var completion = new TaskCompletionSource<IpcMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pendingLock)
            _pending[id] = completion;

        try
        {
            await SendAsync(request, cancellationToken).ConfigureAwait(false);
            return await completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            lock (_pendingLock)
                _pending.Remove(id);
        }
    }

    private async Task SendAsync(IpcMessage message, CancellationToken cancellationToken)
    {
        var writer = _writer;
        if (writer is null)
            throw new IOException("Not connected to the NetTime service.");

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await writer.WriteLineAsync(IpcJson.Serialize(message)).ConfigureAwait(false);
            await writer.FlushAsync().ConfigureAwait(false);
        }
        catch
        {
            FailConnection();
            throw new IOException("Connection to the NetTime service was lost.");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var reader = _reader;
                if (reader is null)
                    break;

                string? line;
                try
                {
                    line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }

                if (line is null)
                    break;

                var message = IpcJson.Deserialize(line);
                if (message is null)
                    continue;

                if (string.Equals(message.Type, "response", StringComparison.OrdinalIgnoreCase))
                {
                    if (string.IsNullOrEmpty(message.Id))
                        continue;

                    TaskCompletionSource<IpcMessage>? completion = null;
                    lock (_pendingLock)
                    {
                        if (_pending.Remove(message.Id, out var found))
                            completion = found;
                    }
                    completion?.TrySetResult(message);
                    continue;
                }

                if (!string.Equals(message.Type, "event", StringComparison.OrdinalIgnoreCase))
                    continue;

                IpcMessage? reply = null;
                try
                {
                    if (EventHandler is not null)
                        reply = await EventHandler(message, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    Log?.Invoke($"IPC event handler failed: {ex.Message}");
                }

                if (reply is null && message.Command == IpcCommands.LargeAdjust)
                {
                    // No UI handler: behave like the original when no client is present.
                    reply = new IpcMessage { Accept = true };
                }

                if (reply is not null)
                {
                    reply.Type = "response";
                    reply.Id = message.Id;
                    try
                    {
                        await SendAsync(reply, cancellationToken).ConfigureAwait(false);
                    }
                    catch
                    {
                        // The connection is already being torn down.
                    }
                }
            }
        }
        finally
        {
            FailConnection();
        }
    }

    private void FailConnection()
    {
        var notify = Interlocked.Exchange(ref _disconnectSignaled, 1) == 0;
        DisposeConnection();

        List<TaskCompletionSource<IpcMessage>> pending;
        lock (_pendingLock)
        {
            pending = _pending.Values.ToList();
            _pending.Clear();
        }

        foreach (var completion in pending)
            completion.TrySetException(new IOException("Connection to the NetTime service was lost."));

        if (notify)
            Disconnected?.Invoke();
    }

    private void DisposeConnection()
    {
        try { _reader?.Dispose(); } catch { }
        try { _writer?.Dispose(); } catch { }
        try { _pipe?.Dispose(); } catch { }
        _reader = null;
        _writer = null;
        _pipe = null;
        try { _readCts?.Cancel(); } catch { }
        try { _readCts?.Dispose(); } catch { }
        _readCts = null;
    }

    public async ValueTask DisposeAsync()
    {
        DisposeConnection();
        if (_readLoop is not null)
        {
            try
            {
                await _readLoop.WaitAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown timeout.
            }
        }
        _connectLock.Dispose();
        _writeLock.Dispose();
    }
}
