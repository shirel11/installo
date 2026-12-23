using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Installo.Studio.Server;

/// <summary>An error answer of the server, with its JSON-RPC code.</summary>
internal sealed class RpcException : Exception
{
    /// <summary>Creates the exception.</summary>
    public RpcException(int code, string message, JsonElement? errorData = null)
        : base(message)
    {
        Code = code;
        ErrorData = errorData;
    }

    /// <summary>The JSON-RPC error code, for example -32601 (unknown method) or -32800 (cancelled).</summary>
    public int Code { get; }

    /// <summary>The <c>error.data</c> of the answer (cloned, safe to keep), or null when the server sent none.</summary>
    public JsonElement? ErrorData { get; }
}

/// <summary>A small JSON-RPC 2.0 client over a <see cref="JsonRpcChannel"/>: requests, notifications and a read loop.</summary>
internal sealed class JsonRpcClient : IDisposable
{
    private readonly JsonRpcChannel _channel;
    private readonly ConcurrentDictionary<long, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly CancellationTokenSource _stop = new();
    private long _nextId;

    /// <summary>Creates the client. Call <see cref="Start"/> to begin reading.</summary>
    public JsonRpcClient(JsonRpcChannel channel) => _channel = channel;

    /// <summary>Raised for each server notification (method and params, params cloned and safe to keep).</summary>
    public event Action<string, JsonElement?>? Notification;

    /// <summary>Raised once when the stream ends or the read loop fails.</summary>
    public event Action? Closed;

    /// <summary>Starts the read loop.</summary>
    public void Start() => _ = Task.Run(ReadLoopAsync);

    /// <summary>Sends a request and waits for the result. Cancelling sends <c>$/cancelRequest</c>.</summary>
    public async Task<JsonElement> RequestAsync(string method, object? parameters, CancellationToken ct = default)
    {
        long id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            // Not cancellable: half a message on the stream would break every message after it.
            ct.ThrowIfCancellationRequested();
            await _channel.WriteAsync(Envelope(id, method, parameters)).ConfigureAwait(false);
        }
        catch
        {
            _pending.TryRemove(id, out _);
            throw;
        }

        using CancellationTokenRegistration reg = ct.Register(() =>
        {
            _ = NotifyAsync("$/cancelRequest", new { id });
        });
        return await tcs.Task.ConfigureAwait(false);
    }

    /// <summary>Sends a notification.</summary>
    public Task NotifyAsync(string method, object? parameters) => _channel.WriteAsync(Envelope(null, method, parameters));

    private static string Envelope(long? id, string method, object? parameters)
    {
        var o = new JsonObject { ["jsonrpc"] = "2.0" };
        if (id is { } i)
        {
            o["id"] = i;
        }

        o["method"] = method;
        if (parameters is not null)
        {
            o["params"] = parameters as JsonNode ?? JsonSerializer.SerializeToNode(parameters);
        }

        return o.ToJsonString();
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                string? text = await _channel.ReadAsync(_stop.Token).ConfigureAwait(false);
                if (text is null)
                {
                    break;
                }

                Dispatch(text);
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException or JsonException)
        {
            // fall through to Closed
        }

        foreach (long id in _pending.Keys)
        {
            if (_pending.TryRemove(id, out TaskCompletionSource<JsonElement>? tcs))
            {
                tcs.TrySetException(new RpcException(-32099, "The Installo server stopped."));
            }
        }

        Closed?.Invoke();
    }

    private void Dispatch(string text)
    {
        using JsonDocument doc = JsonDocument.Parse(text);
        JsonElement root = doc.RootElement;
        bool hasMethod = root.TryGetProperty("method", out JsonElement method);
        bool hasId = root.TryGetProperty("id", out JsonElement id) && id.ValueKind != JsonValueKind.Null;
        if (hasMethod && hasId)
        {
            // A server to client request (workDoneProgress/create, workspace/configuration, ...). We support none.
            _ = _channel.WriteAsync(new JsonObject
            {
                ["jsonrpc"] = "2.0",
                ["id"] = JsonNode.Parse(id.GetRawText()),
                ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Method not supported by the client." },
            }.ToJsonString());
        }
        else if (hasMethod)
        {
            JsonElement? p = root.TryGetProperty("params", out JsonElement pe) ? pe.Clone() : null;
            Notification?.Invoke(method.GetString() ?? string.Empty, p);
        }
        else if (hasId && id.ValueKind == JsonValueKind.Number && id.TryGetInt64(out long key) && _pending.TryRemove(key, out TaskCompletionSource<JsonElement>? tcs))
        {
            if (root.TryGetProperty("error", out JsonElement err))
            {
                int code = err.TryGetProperty("code", out JsonElement c) && c.TryGetInt32(out int ci) ? ci : -32603;
                string message = err.TryGetProperty("message", out JsonElement m) ? m.GetString() ?? string.Empty : string.Empty;
                JsonElement? data = err.TryGetProperty("data", out JsonElement ed) ? ed.Clone() : null;
                tcs.TrySetException(new RpcException(code, message, data));
            }
            else
            {
                tcs.TrySetResult(root.TryGetProperty("result", out JsonElement r) ? r.Clone() : default);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
    }
}
