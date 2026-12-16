using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using Installo.Server;

namespace Installo.Server.Tests;

/// <summary>A minimal LSP style client that talks to an in-process <see cref="InstalloServer"/> over a pair of anonymous pipes.</summary>
internal sealed class TestClient : IAsyncDisposable
{
    // Hang detector only: ICE alone takes about 20 s and slows down when test projects run in parallel.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
    private readonly AnonymousPipeServerStream _toServer = new(PipeDirection.Out, HandleInheritability.None);
    private readonly AnonymousPipeServerStream _fromServer = new(PipeDirection.In, HandleInheritability.None);
    private readonly AnonymousPipeClientStream _serverInput;
    private readonly AnonymousPipeClientStream _serverOutput;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _responses = new();
    private readonly List<JsonElement> _notifications = [];
    private readonly object _gate = new();
    private readonly Task _reader;
    private readonly Task<int> _server;
    private readonly CancellationTokenSource _cts = new();
    private long _nextId;

    public TestClient(ServerOptions? options = null)
    {
        _serverInput = new AnonymousPipeClientStream(PipeDirection.In, _toServer.ClientSafePipeHandle);
        _serverOutput = new AnonymousPipeClientStream(PipeDirection.Out, _fromServer.ClientSafePipeHandle);
        // rundll32 cold start can take many seconds on a loaded runner, so the preview timeout is only a hang detector here.
        options ??= new ServerOptions { DiagnosticsDebounce = TimeSpan.FromMilliseconds(40), PreviewDebounce = TimeSpan.FromMilliseconds(5), PreviewTimeout = TimeSpan.FromSeconds(90) };
        var server = new InstalloServer(_serverInput, _serverOutput, options);
        _server = Task.Run(() => server.RunAsync(_cts.Token));
        _reader = Task.Run(ReadLoopAsync);
    }

    /// <summary>The exit code of the server once it has stopped.</summary>
    public Task<int> ServerExit => _server;

    public async Task<JsonElement> InitializeAsync(string? initializationOptionsJson = null)
    {
        var parameters = initializationOptionsJson is null
            ? """{"processId":null,"rootUri":null,"capabilities":{}}"""
            : $$"""{"processId":null,"rootUri":null,"capabilities":{},"initializationOptions":{{initializationOptionsJson}}}""";
        var response = await RequestAsync("initialize", parameters);
        if (response.TryGetProperty("result", out _))
        {
            await NotifyAsync("initialized", "{}");
        }

        return response;
    }

    /// <summary>Sends a request and waits for the whole response object (<c>result</c> or <c>error</c>).</summary>
    public async Task<JsonElement> RequestAsync(string method, string paramsJson, long? id = null)
    {
        var useId = id ?? Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _responses[useId] = tcs;
        await SendRawAsync($$"""{"jsonrpc":"2.0","id":{{useId}},"method":"{{method}}","params":{{paramsJson}}}""");
        return await tcs.Task.WaitAsync(Timeout);
    }

    /// <summary>Registers interest in the response with a given id (for requests sent as raw bytes).</summary>
    public Task<JsonElement> WaitForResponseAsync(long id)
    {
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _responses[id] = tcs;
        return tcs.Task.WaitAsync(Timeout);
    }

    /// <summary>Starts a request and returns its id and pending response without waiting.</summary>
    public (long Id, Task<JsonElement> Response) StartRequest(string method, string paramsJson)
    {
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _responses[id] = tcs;
        _ = SendRawAsync($$"""{"jsonrpc":"2.0","id":{{id}},"method":"{{method}}","params":{{paramsJson}}}""");
        return (id, tcs.Task.WaitAsync(Timeout));
    }

    public Task NotifyAsync(string method, string paramsJson) =>
        SendRawAsync($$"""{"jsonrpc":"2.0","method":"{{method}}","params":{{paramsJson}}}""");

    public async Task SendRawAsync(string json)
    {
        var body = Encoding.UTF8.GetBytes(json);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await _toServer.WriteAsync(header);
        await _toServer.WriteAsync(body);
        await _toServer.FlushAsync();
    }

    public Task SendBytesAsync(byte[] bytes) => _toServer.WriteAsync(bytes).AsTask();

    public Task OpenAsync(string uri, string text, int version = 1) =>
        NotifyAsync("textDocument/didOpen", $$$"""{"textDocument":{"uri":{{{JsonSerializer.Serialize(uri)}}},"languageId":"yaml","version":{{{version}}},"text":{{{JsonSerializer.Serialize(text)}}}}}""");

    public Task ChangeAsync(string uri, string text, int version) =>
        NotifyAsync("textDocument/didChange", $$"""{"textDocument":{"uri":{{JsonSerializer.Serialize(uri)}},"version":{{version}}},"contentChanges":[{"text":{{JsonSerializer.Serialize(text)}}}]}""");

    /// <summary>Waits for a notification that matches; earlier ones that matched before are returned first.</summary>
    public async Task<JsonElement> WaitForNotificationAsync(string method, Func<JsonElement, bool>? predicate = null)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (DateTime.UtcNow < deadline)
        {
            lock (_gate)
            {
                foreach (var n in _notifications)
                {
                    if (n.GetProperty("method").GetString() == method && (predicate is null || predicate(n.GetProperty("params"))))
                    {
                        return n.GetProperty("params");
                    }
                }
            }

            await Task.Delay(10);
        }

        throw new TimeoutException($"No '{method}' notification arrived.");
    }

    public List<JsonElement> Notifications(string method)
    {
        lock (_gate)
        {
            return _notifications.Where(n => n.GetProperty("method").GetString() == method).Select(n => n.GetProperty("params")).ToList();
        }
    }

    public Task<JsonElement> WaitForDiagnosticsAsync(string uri, Func<JsonElement, bool>? predicate = null) =>
        WaitForNotificationAsync("textDocument/publishDiagnostics", p => p.GetProperty("uri").GetString() == uri && (predicate is null || predicate(p)));

    /// <summary>Returns <c>result</c> of a response or fails the test with the error.</summary>
    public static JsonElement Result(JsonElement response) =>
        response.TryGetProperty("result", out var r) ? r : throw new InvalidOperationException("Error response: " + response.GetRawText());

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var length = -1;
                while (true)
                {
                    var line = await ReadLineAsync();
                    if (line is null)
                    {
                        return;
                    }

                    if (line.Length == 0)
                    {
                        break;
                    }

                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                    {
                        length = int.Parse(line["Content-Length:".Length..].Trim());
                    }
                }

                var body = new byte[length];
                var read = 0;
                while (read < length)
                {
                    var n = await _fromServer.ReadAsync(body.AsMemory(read, length - read));
                    if (n == 0)
                    {
                        return;
                    }

                    read += n;
                }

                var message = JsonDocument.Parse(body).RootElement.Clone();
                if (message.TryGetProperty("method", out _))
                {
                    lock (_gate)
                    {
                        _notifications.Add(message);
                    }
                }
                else if (message.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number && _responses.TryRemove(id.GetInt64(), out var tcs))
                {
                    tcs.TrySetResult(message);
                }
                else
                {
                    // An error response for an unparseable request carries a null id.
                    lock (_gate)
                    {
                        _notifications.Add(JsonDocument.Parse($$"""{"method":"$test/nullIdResponse","params":{{message.GetRawText()}}}""").RootElement.Clone());
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The server closed its end.
        }
    }

    private async Task<string?> ReadLineAsync()
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (true)
        {
            if (await _fromServer.ReadAsync(one) == 0)
            {
                return null;
            }

            if (one[0] == '\n')
            {
                if (bytes.Count > 0 && bytes[^1] == '\r')
                {
                    bytes.RemoveAt(bytes.Count - 1);
                }

                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            bytes.Add(one[0]);
        }
    }

    /// <summary>Closes the input pipe (like a closed stdin) and waits for the server to stop.</summary>
    public async Task<int> CloseInputAsync()
    {
        _toServer.Dispose();
        return await _server.WaitAsync(Timeout);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _toServer.Dispose();
        try
        {
            await _server.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            // The test already failed or finished; do not hide that with a cleanup problem.
        }

        _serverInput.Dispose();
        _serverOutput.Dispose();
        _fromServer.Dispose();
        try
        {
            await _reader.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
        {
            // Same as above.
        }
    }
}
