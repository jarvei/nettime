using System.Globalization;
using System.IO.Pipes;
using System.Text;

namespace NetTime.Core;

/// <summary>
/// Duplex, line-delimited JSON named-pipe server replacing the shared-memory/event IPC
/// of NetTime 2.0.  One GUI client is expected, like the original application.
/// </summary>
public sealed class IpcServer : IAsyncDisposable
{
    private readonly string _pipeName;
    private readonly Func<IpcMessage, CancellationToken, Task<IpcMessage>> _requestHandler;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<Connection> _connections = new();
    private readonly List<Task> _connectionTasks = new();
    private readonly object _connectionsLock = new();
    private readonly Dictionary<string, PendingRequest> _pending = new();
    private readonly object _pendingLock = new();
    private Task? _acceptLoop;
    private long _nextId;

    public event Action<string>? Log;

    public IpcServer(string pipeName, Func<IpcMessage, CancellationToken, Task<IpcMessage>> requestHandler)
    {
        _pipeName = pipeName;
        _requestHandler = requestHandler;
    }

    public void Start()
    {
        if (_acceptLoop is not null)
            return;
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(
                    _pipeName,
                    PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous);
                await pipe.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                break;
            }
            catch (Exception ex)
            {
                pipe?.Dispose();
                Log?.Invoke($"IPC accept failed: {ex.Message}");
                try
                {
                    await Task.Delay(250, cancellationToken).ConfigureAwait(false);
                }
                catch
                {
                    break;
                }
                continue;
            }

            var connection = new Connection(pipe);
            lock (_connectionsLock)
            {
                _connections.Add(connection);
                _connectionTasks.Add(HandleConnectionAsync(connection, cancellationToken));
            }
        }
    }

    private async Task HandleConnectionAsync(Connection connection, CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                string? line;
                try
                {
                    line = await connection.Reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (IOException)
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
                    CompletePending(message);
                    continue;
                }

                if (!string.Equals(message.Type, "request", StringComparison.OrdinalIgnoreCase))
                    continue;

                IpcMessage response;
                try
                {
                    response = await _requestHandler(message, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    response = new IpcMessage { Ok = false, Error = ex.Message };
                }

                response.Type = "response";
                response.Id = message.Id;
                await SendAsync(connection, response, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            RemoveConnection(connection);
        }
    }

    private void CompletePending(IpcMessage response)
    {
        if (string.IsNullOrEmpty(response.Id))
            return;

        PendingRequest? pending = null;
        lock (_pendingLock)
        {
            if (_pending.Remove(response.Id, out var found))
                pending = found;
        }
        pending?.Completion.TrySetResult(response);
    }

    private void RemoveConnection(Connection connection)
    {
        lock (_connectionsLock)
            _connections.Remove(connection);

        List<PendingRequest> failed = new();
        lock (_pendingLock)
        {
            foreach (var id in _pending.Where(kv => ReferenceEquals(kv.Value.Connection, connection))
                         .Select(kv => kv.Key).ToList())
            {
                if (_pending.Remove(id, out var pending))
                    failed.Add(pending);
            }
        }

        foreach (var pending in failed)
            pending.Completion.TrySetResult(null);

        connection.Dispose();
    }

    private static async Task<bool> SendAsync(Connection connection, IpcMessage message, CancellationToken cancellationToken)
    {
        try
        {
            await connection.WriteLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await connection.Writer.WriteLineAsync(IpcJson.Serialize(message)).ConfigureAwait(false);
                await connection.Writer.FlushAsync().ConfigureAwait(false);
                return true;
            }
            finally
            {
                connection.WriteLock.Release();
            }
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Sends an event to the first connected client and waits for its response.
    /// Returns null when no client is connected or the client disconnects.
    /// </summary>
    public async Task<IpcMessage?> AskClientAsync(IpcMessage eventMessage, CancellationToken cancellationToken = default)
    {
        Connection? connection;
        lock (_connectionsLock)
            connection = _connections.FirstOrDefault();

        if (connection is null)
            return null;

        var id = Interlocked.Increment(ref _nextId).ToString(CultureInfo.InvariantCulture);
        eventMessage.Type = "event";
        eventMessage.Id = id;

        var pending = new PendingRequest(connection);
        lock (_pendingLock)
            _pending[id] = pending;

        try
        {
            if (!await SendAsync(connection, eventMessage, cancellationToken).ConfigureAwait(false))
                return null;
            return await pending.Completion.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            lock (_pendingLock)
                _pending.Remove(id);
        }
    }

    public async Task BroadcastAsync(IpcMessage message, CancellationToken cancellationToken = default)
    {
        Connection[] snapshot;
        lock (_connectionsLock)
            snapshot = _connections.ToArray();

        foreach (var connection in snapshot)
            await SendAsync(connection, message, cancellationToken).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();

        Connection[] snapshot;
        lock (_connectionsLock)
            snapshot = _connections.ToArray();
        foreach (var connection in snapshot)
            connection.Dispose();

        if (_acceptLoop is not null)
        {
            try
            {
                await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown timeout.
            }
        }

        Task[] tasks;
        lock (_connectionsLock)
            tasks = _connectionTasks.ToArray();
        try
        {
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
        }
        catch
        {
            // Ignore shutdown timeout.
        }

        List<PendingRequest> leftover;
        lock (_pendingLock)
        {
            leftover = _pending.Values.ToList();
            _pending.Clear();
        }
        foreach (var pending in leftover)
            pending.Completion.TrySetResult(null);

        _cts.Dispose();
    }

    private sealed class PendingRequest
    {
        public PendingRequest(Connection connection)
        {
            Connection = connection;
        }

        public Connection Connection { get; }
        public TaskCompletionSource<IpcMessage?> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Connection : IDisposable
    {
        public Connection(NamedPipeServerStream pipe)
        {
            Pipe = pipe;
            Reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, 4096, leaveOpen: true);
            Writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };
        }

        public NamedPipeServerStream Pipe { get; }
        public StreamReader Reader { get; }
        public StreamWriter Writer { get; }
        public SemaphoreSlim WriteLock { get; } = new(1, 1);

        public void Dispose()
        {
            try { Reader.Dispose(); } catch { }
            try { Writer.Dispose(); } catch { }
            try { Pipe.Dispose(); } catch { }
            try { WriteLock.Dispose(); } catch { }
        }
    }
}
