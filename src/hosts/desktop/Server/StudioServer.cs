using System.Diagnostics;
using System.Text.Json;

namespace Installo.Studio.Server;

/// <summary>The state of the language server for the status bar.</summary>
internal enum ServerState
{
    /// <summary>Not started yet, or stopped by the app.</summary>
    Stopped,

    /// <summary>Starting the process and the handshake.</summary>
    Starting,

    /// <summary>Ready for requests.</summary>
    Running,

    /// <summary>The process ended and a new one is starting.</summary>
    Restarting,

    /// <summary>No server found, or it kept crashing.</summary>
    Failed,
}

/// <summary>What the host sends to the server about the open document.</summary>
/// <param name="Uri">File URI.</param>
/// <param name="Text">Text.</param>
/// <param name="Version">Document version.</param>
internal sealed record OpenDocumentInfo(string Uri, string Text, int Version);

/// <summary>
/// Keeps one <c>installo serve --stdio</c> process and one LSP session. Restarts the process after a crash (at most
/// three times in a minute) and re-opens the current document.
/// </summary>
internal sealed class StudioServer : IDisposable
{
    /// <summary>Protocol version of <c>installo serve</c> this client speaks.</summary>
    public const string ProtocolVersion = "1.0";

    private readonly Func<ServerCommand?> _locate;
    private readonly Func<OpenDocumentInfo?> _currentDocument;
    private readonly List<DateTime> _crashes = [];
    private readonly object _gate = new();
    private Process? _process;
    private JsonRpcClient? _client;
    private Task<bool>? _starting;
    private bool _disposed;

    /// <summary>Creates the server holder.</summary>
    /// <param name="locate">Finds the command to run.</param>
    /// <param name="currentDocument">The document to re-open after a restart.</param>
    public StudioServer(Func<ServerCommand?> locate, Func<OpenDocumentInfo?> currentDocument)
    {
        _locate = locate;
        _currentDocument = currentDocument;
    }

    /// <summary>Raised when the state changes. The second argument is a readable detail (may be empty).</summary>
    public event Action<ServerState, string>? StateChanged;

    /// <summary>Raised for every server notification.</summary>
    public event Action<string, JsonElement?>? Notification;

    /// <summary>The current state.</summary>
    public ServerState State { get; private set; } = ServerState.Stopped;

    /// <summary>Starts the server once; later calls share the same start. Returns false when it cannot run.</summary>
    public Task<bool> EnsureStartedAsync()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return Task.FromResult(false);
            }

            _starting ??= StartAsync();
            return _starting;
        }
    }

    /// <summary>Sends a request. Throws <see cref="RpcException"/> with -32601 when there is no server.</summary>
    public async Task<JsonElement> RequestAsync(string method, object? parameters, CancellationToken ct = default)
    {
        if (!await EnsureStartedAsync().ConfigureAwait(false) || _client is not { } client)
        {
            throw new RpcException(-32601, "The Installo language server is not running.");
        }

        return await client.RequestAsync(method, parameters, ct).ConfigureAwait(false);
    }

    /// <summary>Tells the server a document was opened.</summary>
    public Task DidOpenAsync(OpenDocumentInfo doc) =>
        SendAsync("textDocument/didOpen", new
        {
            textDocument = new { uri = doc.Uri, languageId = "yaml", version = doc.Version, text = doc.Text },
        });

    /// <summary>Tells the server the document text changed (full sync).</summary>
    public Task DidChangeAsync(OpenDocumentInfo doc) =>
        SendAsync("textDocument/didChange", new
        {
            textDocument = new { uri = doc.Uri, version = doc.Version },
            contentChanges = new[] { new { text = doc.Text } },
        });

    /// <summary>Tells the server the document was saved.</summary>
    public Task DidSaveAsync(OpenDocumentInfo doc) =>
        SendAsync("textDocument/didSave", new { textDocument = new { uri = doc.Uri }, text = doc.Text });

    /// <summary>Tells the server a document was closed.</summary>
    public Task DidCloseAsync(string uri) =>
        SendAsync("textDocument/didClose", new { textDocument = new { uri } });

    /// <summary>Stops the process and starts a new one.</summary>
    public async Task RestartAsync()
    {
        StopProcess();
        lock (_gate)
        {
            _starting = null;
            _crashes.Clear();
        }

        await EnsureStartedAsync().ConfigureAwait(false);
    }

    private async Task SendAsync(string method, object parameters)
    {
        if (_client is not { } client)
        {
            return;
        }

        try
        {
            await client.NotifyAsync(method, parameters).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // The process is gone; the restart logic re-opens the document.
        }
    }

    private async Task<bool> StartAsync()
    {
        ServerCommand? command = _locate();
        if (command is null)
        {
            Set(ServerState.Failed, "installo not found");
            return false;
        }

        Set(ServerState.Starting, command.Source.ToString());
        var psi = new ProcessStartInfo(command.Command)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (string a in command.Arguments)
        {
            psi.ArgumentList.Add(a);
        }

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new InvalidOperationException("The process did not start.");
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Set(ServerState.Failed, e.Message);
            return false;
        }

        process.ErrorDataReceived += (_, _) => { };
        process.BeginErrorReadLine();
        var client = new JsonRpcClient(new JsonRpcChannel(process.StandardOutput.BaseStream, process.StandardInput.BaseStream));
        client.Notification += (m, p) => Notification?.Invoke(m, p);
        client.Closed += () => OnClosed(process);
        client.Start();
        _process = process;
        _client = client;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await client.RequestAsync("initialize", new
            {
                processId = Environment.ProcessId,
                clientInfo = new { name = "Installo Studio" },
                rootUri = (string?)null,
                capabilities = new { },
                initializationOptions = new { protocolVersion = ProtocolVersion },
            }, timeout.Token).ConfigureAwait(false);
            await client.NotifyAsync("initialized", new { }).ConfigureAwait(false);
        }
        catch (Exception e) when (e is RpcException or OperationCanceledException or IOException)
        {
            StopProcess();
            Set(ServerState.Failed, e.Message);
            return false;
        }

        Set(ServerState.Running, string.Empty);
        if (_currentDocument() is { } doc)
        {
            await DidOpenAsync(doc).ConfigureAwait(false);
        }

        return true;
    }

    private void OnClosed(Process process)
    {
        if (!ReferenceEquals(_process, process) || _disposed)
        {
            return;
        }

        _process = null;
        _client = null;
        DateTime now = DateTime.UtcNow;
        bool restart;
        lock (_gate)
        {
            _crashes.RemoveAll(t => now - t > TimeSpan.FromMinutes(1));
            _crashes.Add(now);
            restart = _crashes.Count <= 3;
            _starting = null;
        }

        if (restart)
        {
            Set(ServerState.Restarting, string.Empty);
            _ = EnsureStartedAsync();
        }
        else
        {
            Set(ServerState.Failed, "The server kept crashing.");
        }
    }

    private void StopProcess()
    {
        Process? p = _process;
        _process = null;
        _client?.Dispose();
        _client = null;
        if (p is null)
        {
            return;
        }

        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // already gone
        }

        p.Dispose();
    }

    private void Set(ServerState state, string detail)
    {
        State = state;
        StateChanged?.Invoke(state, detail);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        StopProcess();
    }
}
