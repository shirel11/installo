using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using Installo.Core.Diagnostics;
using Installo.Server.Language;
using Installo.Server.Protocol;

namespace Installo.Server;

/// <summary>
/// The Installo language and automation server: JSON-RPC 2.0 over a pair of streams with LSP <c>Content-Length</c>
/// framing. One instance serves one editor. See <c>PROTOCOL.md</c> for the methods.
/// </summary>
public sealed partial class InstalloServer
{
    /// <summary>Protocol version in <c>major.minor</c> form. A client with a different major version is refused.</summary>
    public const string ProtocolVersion = "1.1";

    private readonly MessageFraming _framing;
    private readonly ServerOptions _options;
    private readonly ConcurrentDictionary<string, TextDocument> _documents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _diagnosticTimers = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Task, byte> _running = new();
    private readonly Operations.PreviewService _preview;
    private readonly SemaphoreSlim _buildGate = new(1, 1);
    private readonly object _logGate = new();
    private bool _initialized;
    private bool _shutdown;

    /// <summary>Creates a server over the given streams. Nothing is read until <see cref="RunAsync"/>.</summary>
    /// <param name="input">Messages from the editor (standard input).</param>
    /// <param name="output">Messages to the editor (standard output). Nothing else may write to it.</param>
    /// <param name="options">Settings; null for the defaults.</param>
    public InstalloServer(Stream input, Stream output, ServerOptions? options = null)
    {
        _options = options ?? new ServerOptions();
        _framing = new MessageFraming(input, output);
        _preview = new Operations.PreviewService(_options);
    }

    /// <summary>The version of this server assembly.</summary>
    public static string ServerVersion =>
        (typeof(InstalloServer).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];

    /// <summary>
    /// Serves requests until the client sends <c>exit</c> or the input stream ends.
    /// Returns 0 after a clean <c>shutdown</c> and <c>exit</c> (or when the input simply ends), 1 for <c>exit</c> without <c>shutdown</c>.
    /// </summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken = default)
    {
        var exitCode = 0;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                byte[]? body;
                try
                {
                    body = await _framing.ReadAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (IOException ex)
                {
                    Log("input failed: " + ex.Message);
                    break;
                }

                if (body is null)
                {
                    Log("input closed, exiting");
                    break;
                }

                JsonElement message;
                try
                {
                    using var document = JsonDocument.Parse(body);
                    message = document.RootElement.Clone();
                }
                catch (JsonException ex)
                {
                    await SendErrorAsync(null, RpcErrors.ParseError, "Parse error: " + ex.Message).ConfigureAwait(false);
                    continue;
                }

                try
                {
                    if (await ProcessMessageAsync(message).ConfigureAwait(false) is { } code)
                    {
                        exitCode = code;
                        break;
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    Log("message handling failed: " + ex);
                }
            }
        }
        finally
        {
            foreach (var cts in _pending.Values)
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }

            foreach (var cts in _diagnosticTimers.Values)
            {
                await cts.CancelAsync().ConfigureAwait(false);
            }

            try
            {
                await Task.WhenAll(_running.Keys).WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                // Handlers that ignore cancellation are abandoned when the process exits.
            }
        }

        return exitCode;
    }

    /// <summary>Returns an exit code when the server must stop, otherwise null.</summary>
    private async Task<int?> ProcessMessageAsync(JsonElement message)
    {
        if (message.ValueKind != JsonValueKind.Object)
        {
            await SendErrorAsync(null, RpcErrors.InvalidRequest, "A message must be a JSON object.").ConfigureAwait(false);
            return null;
        }

        var hasId = message.TryGetProperty("id", out var id);
        if (!message.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
        {
            // A response to a request of ours (the server sends none) or garbage: nothing to do, unless it wanted an answer.
            if (hasId && !message.TryGetProperty("result", out _) && !message.TryGetProperty("error", out _))
            {
                await SendErrorAsync(id, RpcErrors.InvalidRequest, "Missing method.").ConfigureAwait(false);
            }

            return null;
        }

        var method = methodElement.GetString()!;
        var parameters = message.TryGetProperty("params", out var p) ? p : default;

        if (!hasId || id.ValueKind == JsonValueKind.Null)
        {
            return await HandleNotificationAsync(method, parameters).ConfigureAwait(false);
        }

        if (id.ValueKind is not (JsonValueKind.Number or JsonValueKind.String))
        {
            await SendErrorAsync(null, RpcErrors.InvalidRequest, "The request id must be a number or a string.").ConfigureAwait(false);
            return null;
        }

        var cancellation = new CancellationTokenSource();
        var key = id.GetRawText();
        _pending[key] = cancellation;
        var task = Task.Run(() => HandleRequestAsync(id, key, method, parameters, cancellation));
        _running[task] = 0;
        _ = task.ContinueWith(t => _running.TryRemove(t, out _), TaskScheduler.Default);
        return null;
    }

    private async Task HandleRequestAsync(JsonElement id, string key, string method, JsonElement parameters, CancellationTokenSource cancellation)
    {
        try
        {
            var result = await DispatchRequestAsync(method, parameters, id, cancellation.Token).ConfigureAwait(false);
            await SendResultAsync(id, result).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await SendErrorAsync(id, RpcErrors.RequestCancelled, "The request was cancelled.").ConfigureAwait(false);
        }
        catch (RpcException ex)
        {
            await SendErrorAsync(id, ex.Code, ex.Message, ex.Details).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Log($"{method} failed: {ex}");
            await SendErrorAsync(id, RpcErrors.InternalError, $"{method} failed: {ex.Message}").ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(key, out _);
            cancellation.Dispose();
        }
    }

    private async Task<object?> DispatchRequestAsync(string method, JsonElement p, JsonElement id, CancellationToken ct)
    {
        switch (method)
        {
            case "initialize":
                return Initialize(p);
            case "installo/version":
                return VersionHandshake(p);
            case "shutdown":
                _shutdown = true;
                return null;
        }

        if (!_initialized)
        {
            throw new RpcException(RpcErrors.ServerNotInitialized, "The server is not initialized. Send 'initialize' first.");
        }

        if (_shutdown)
        {
            throw new RpcException(RpcErrors.InvalidRequest, "The server is shutting down.");
        }

        return method switch
        {
            "textDocument/hover" => Hover(p),
            "textDocument/completion" => Completion(p),
            "textDocument/documentSymbol" => DocumentSymbols(p),
            "installo/model" => Model(p),
            "installo/build" => await BuildAsync(p, id, ct).ConfigureAwait(false),
            "installo/validate" => await ValidateAsync(p, ct).ConfigureAwait(false),
            "installo/diff" => await DiffAsync(p, ct).ConfigureAwait(false),
            "installo/test" => await TestAsync(p, id, ct).ConfigureAwait(false),
            "installo/preview" => await PreviewAsync(p, ct).ConfigureAwait(false),
            "installo/tryUi" => await TryUiAsync(p, ct).ConfigureAwait(false),
            "installo/inspectProject" => InspectProject(p),
            "installo/scanFolder" => ScanFolder(p),
            "installo/detectVersion" => DetectVersion(p),
            "installo/resolveFiles" => ResolveFiles(p),
            "installo/readImage" => ReadImage(p),
            "installo/hashFile" => await HashFileAsync(p, ct).ConfigureAwait(false),
            "installo/references" => References(p),
            "installo/builtinTexts" => BuiltInTexts(p),
            "installo/import" => await ImportAsync(p, ct).ConfigureAwait(false),
            "installo/templates" => Templates(),
            "installo/init" => Init(p),
            "installo/sign" => await SignAsync(p, id, ct).ConfigureAwait(false),
            "installo/outputs" => await OutputsAsync(p, id, ct).ConfigureAwait(false),
            "installo/patch" => await PatchAsync(p, id, ct).ConfigureAwait(false),
            "installo/patchShow" => await PatchShowAsync(p, ct).ConfigureAwait(false),
            "installo/transform" => await TransformAsync(p, id, ct).ConfigureAwait(false),
            "installo/transformShow" => await TransformShowAsync(p, ct).ConfigureAwait(false),
            "installo/feed" => await FeedAsync(p, ct).ConfigureAwait(false),
            "installo/analyzeLog" => await AnalyzeLogAsync(p, ct).ConfigureAwait(false),
            "installo/doctor" => await DoctorAsync(p, ct).ConfigureAwait(false),
            "installo/explain" => Explain(p),
            "installo/quickFixes" => QuickFixList(p),
            "installo/suggest" => await SuggestAsync(p, ct).ConfigureAwait(false),
            _ => throw new RpcException(RpcErrors.MethodNotFound, $"Method '{method}' is not supported."),
        };
    }

    private async Task<int?> HandleNotificationAsync(string method, JsonElement p)
    {
        switch (method)
        {
            case "exit":
                return _shutdown ? 0 : 1;
            case "$/cancelRequest":
                if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("id", out var target) && _pending.TryGetValue(target.GetRawText(), out var cts))
                {
                    await cts.CancelAsync().ConfigureAwait(false);
                }

                return null;
            case "initialized":
                return null;
        }

        if (!_initialized || _shutdown)
        {
            return null;
        }

        switch (method)
        {
            case "textDocument/didOpen":
                DidOpen(p);
                break;
            case "textDocument/didChange":
                DidChange(p);
                break;
            case "textDocument/didSave":
                if (p.GetObject("textDocument").GetString("uri") is { } saved && _documents.ContainsKey(saved))
                {
                    ScheduleDiagnostics(saved, immediate: true);
                }

                break;
            case "textDocument/didClose":
                await DidCloseAsync(p).ConfigureAwait(false);
                break;
            default:
                Log("ignored notification " + method);
                break;
        }

        return null;
    }

    private object Initialize(JsonElement p)
    {
        CheckClientVersion(p.GetObject("initializationOptions").GetString("protocolVersion"));
        _initialized = true;
        return new
        {
            capabilities = new
            {
                positionEncoding = "utf-16",
                textDocumentSync = new { openClose = true, change = 1, save = new { includeText = false } },
                hoverProvider = true,
                completionProvider = new { triggerCharacters = new[] { ":", " ", "/", "\\", "-" }, resolveProvider = false },
                documentSymbolProvider = true,
            },
            serverInfo = new { name = "installo-server", version = ServerVersion },
            installo = new { protocolVersion = ProtocolVersion },
        };
    }

    private static object VersionHandshake(JsonElement p)
    {
        CheckClientVersion(p.GetString("protocolVersion"));
        return new { protocolVersion = ProtocolVersion, serverVersion = ServerVersion, name = "installo-server" };
    }

    private static void CheckClientVersion(string? clientVersion)
    {
        if (clientVersion is null)
        {
            return;
        }

        var clientMajor = clientVersion.Split('.')[0];
        var serverMajor = ProtocolVersion.Split('.')[0];
        if (!int.TryParse(clientMajor, out _) || clientMajor != serverMajor)
        {
            throw new RpcException(
                RpcErrors.VersionMismatch,
                $"Protocol version mismatch: the client speaks {clientVersion}, this server speaks {ProtocolVersion}. Update the editor extension or the installo tool.",
                new { serverProtocolVersion = ProtocolVersion, clientProtocolVersion = clientVersion });
        }
    }

    // ---- output ---------------------------------------------------------------------------------------------

    internal Task SendNotificationAsync(string method, object? parameters) =>
        WriteAsync(writer =>
        {
            writer.WriteString("jsonrpc", "2.0");
            writer.WriteString("method", method);
            writer.WritePropertyName("params");
            JsonSerializer.Serialize(writer, parameters, RpcJson.Options);
        });

    private Task SendResultAsync(JsonElement id, object? result) =>
        WriteAsync(writer =>
        {
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            id.WriteTo(writer);
            writer.WritePropertyName("result");
            JsonSerializer.Serialize(writer, result, RpcJson.Options);
        });

    private Task SendErrorAsync(JsonElement? id, int code, string message, object? data = null) =>
        WriteAsync(writer =>
        {
            writer.WriteString("jsonrpc", "2.0");
            writer.WritePropertyName("id");
            if (id is { } value)
            {
                value.WriteTo(writer);
            }
            else
            {
                writer.WriteNullValue();
            }

            writer.WritePropertyName("error");
            writer.WriteStartObject();
            writer.WriteNumber("code", code);
            writer.WriteString("message", message);
            if (data is not null)
            {
                writer.WritePropertyName("data");
                JsonSerializer.Serialize(writer, data, RpcJson.Options);
            }

            writer.WriteEndObject();
        });

    private async Task WriteAsync(Action<Utf8JsonWriter> body)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            body(writer);
            writer.WriteEndObject();
        }

        try
        {
            await _framing.WriteAsync(buffer.ToArray(), CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            Log("output failed: " + ex.Message);
        }
    }

    internal void Log(string line)
    {
        if (_options.Log is not { } log)
        {
            return;
        }

        lock (_logGate)
        {
            try
            {
                log.WriteLine($"[installo-server] {line}");
                log.Flush();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                // Logging must never break the protocol.
            }
        }
    }
}


