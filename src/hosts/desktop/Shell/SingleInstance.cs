using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Installo.Studio.Shell;

/// <summary>
/// One running app per Windows user. The first instance owns a named mutex and listens on a named pipe; later
/// instances send their file arguments through the pipe and exit.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private Mutex? _mutex;

    /// <summary>Creates the guard for a name (different names do not interfere, which the tests rely on).</summary>
    public SingleInstance(string name)
    {
        _pipeName = "pipe." + name;
        MutexName = "Local\\" + name;
    }

    /// <summary>The default name, unique per Windows user session.</summary>
    public static string DefaultName => "Installo.Studio." + Environment.UserName;

    /// <summary>The mutex name (in the session-local namespace).</summary>
    public string MutexName { get; }

    /// <summary>Raised on a thread pool thread when another instance forwards its arguments.</summary>
    public event Action<StartupArguments>? ArgumentsReceived;

    /// <summary>Tries to become the primary instance. Returns false when another one is already running.</summary>
    public bool TryBecomePrimary()
    {
        _mutex = new Mutex(true, MutexName, out bool created);
        if (!created)
        {
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        // Create the first pipe instance before returning, so a second instance that starts right after this
        // call finds the pipe even when the thread pool is busy (a Task.Run start can be delayed for seconds).
        NamedPipeServerStream first = CreateServer();
        _ = Task.Factory.StartNew(() => ListenAsync(first), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
        return true;
    }

    private NamedPipeServerStream CreateServer() => new(
        _pipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    /// <summary>Sends arguments to the primary instance. Returns false when it could not be reached.</summary>
    public bool Forward(StartupArguments args, TimeSpan timeout)
    {
        byte[] payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(args.Files));
        DateTime deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            int remaining = (int)Math.Max(1, (deadline - DateTime.UtcNow).TotalMilliseconds);
            try
            {
                using var client = new NamedPipeClientStream(".", _pipeName, PipeDirection.Out);
                client.Connect(remaining);
                client.Write(payload, 0, payload.Length);
                client.Flush();
                return true;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                // The listener recreates its pipe between two clients, so a failed attempt is retried until the deadline.
                if (DateTime.UtcNow >= deadline)
                {
                    return false;
                }

                Thread.Sleep(25);
            }
        }
    }

    private async Task ListenAsync(NamedPipeServerStream? next)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using NamedPipeServerStream server = next ?? CreateServer();
                next = null;
                await server.WaitForConnectionAsync(_stop.Token).ConfigureAwait(false);
                using var memory = new MemoryStream();
                await server.CopyToAsync(memory, _stop.Token).ConfigureAwait(false);
                string[]? files = JsonSerializer.Deserialize<string[]>(Encoding.UTF8.GetString(memory.ToArray()));
                if (files is not null)
                {
                    ArgumentsReceived?.Invoke(new StartupArguments(files));
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or JsonException)
            {
                // a broken client must not stop the listener
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop.Cancel();
        if (_mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // released by another thread's exit
            }

            _mutex.Dispose();
        }

        _stop.Dispose();
    }
}
