using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using Installo.Studio.Documents;
using Installo.Studio.Hosting;
using Installo.Studio.Protocol;
using Installo.Studio.Server;
using Installo.Studio.Shell;
using Microsoft.Web.WebView2.Core;

namespace Installo.Studio;

/// <summary>The WebView2 hosting and the host side of the Studio message contract (docs/studio-host-protocol.md).</summary>
public partial class MainWindow
{
    private static readonly string[] SafeOpenExtensions =
        [".txt", ".md", ".json", ".yaml", ".yml", ".xml", ".rtf", ".config", ".ini", ".log", ".png", ".jpg", ".jpeg", ".bmp", ".ico", ".svg"];

    private readonly Dictionary<string, JsonElement> _diagnostics = [];
    private readonly Dictionary<string, CancellationTokenSource> _webRequests = [];
    private TaskCompletionSource? _flush;
    private int _flushId;
    private bool _webReceivedReady;
    private bool _pageInitialized;
    private CoreWebView2Environment? _webEnvironment;
    private string? _errorLinkUrl;

    private string BundleFolder => Path.Combine(StudioPaths.AppFolder, "studio-web");

    private async Task InitWebViewAsync()
    {
        if (WebViewRuntime.GetVersion() is null)
        {
            ShowError(Loc.T("webviewMissingTitle"), Loc.T("webviewMissingText"), Loc.T("webviewDownload"), WebViewRuntime.DownloadUrl, Loc.T("webviewRetry"));
            return;
        }

        try
        {
            var options = new CoreWebView2EnvironmentOptions { Language = Loc.IsHebrew ? "he" : "en-US" };
            _webEnvironment = await CoreWebView2Environment.CreateAsync(null, StudioPaths.WebViewData, options);
            await Web.EnsureCoreWebView2Async(_webEnvironment);
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or InvalidOperationException or System.Runtime.InteropServices.COMException or IOException or ArgumentException)
        {
            ShowError(Loc.T("webviewMissingTitle"), Loc.T("webviewFailed", e.Message), Loc.T("webviewDownload"), WebViewRuntime.DownloadUrl, Loc.T("webviewRetry"));
            return;
        }

        CoreWebView2 core = Web.CoreWebView2;
        ConfigureCore(core);
        await core.AddScriptToExecuteOnDocumentCreatedAsync(StudioPage.HostShim);
        core.Navigate(StudioPage.IndexUrl);
    }

    private void ConfigureCore(CoreWebView2 core)
    {
        CoreWebView2Settings s = core.Settings;
#if DEBUG
        const bool debug = true;
#else
        const bool debug = false;
#endif
        s.AreDevToolsEnabled = debug;
        s.AreDefaultContextMenusEnabled = debug;
        s.AreBrowserAcceleratorKeysEnabled = debug;
        s.IsStatusBarEnabled = false;
        s.IsZoomControlEnabled = false;
        s.IsPasswordAutosaveEnabled = false;
        s.IsGeneralAutofillEnabled = false;
        s.AreHostObjectsAllowed = false;
        s.IsWebMessageEnabled = true;
        s.IsScriptEnabled = true;

        // The page and its files are served by the host for https://studio.installo/ (a virtual host). The folder mapping API
        // (SetVirtualHostNameToFolderMapping) is not used: it bypasses WebResourceRequested, and index.html must carry a CSP
        // with a fresh nonce on every load.
        core.AddWebResourceRequestedFilter(StudioPage.Origin + "/*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += OnWebResourceRequested;
        core.NavigationStarting += OnNavigationStarting;
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            OpenExternal(e.Uri);
        };
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.WebMessageReceived += OnWebMessageReceived;
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind is CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            {
                _webReceivedReady = false;
                _pageInitialized = false;
                Dispatcher.InvokeAsync(core.Reload);
            }
        };
        core.NavigationCompleted += (_, _) => Web.Focus();
    }

    private void ApplyThemeToWebBackground()
    {
        string bg = _theme.Vars["--installo-bg"];
        var c = (Color)ColorConverter.ConvertFromString(bg);
        Web.DefaultBackgroundColor = System.Drawing.Color.FromArgb(c.A, c.R, c.G, c.B);
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        string path = Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out Uri? uri) ? uri.AbsolutePath : "/";
        bool get = string.Equals(e.Request.Method, "GET", StringComparison.OrdinalIgnoreCase);
        if (get && BundleFiles.IsIndex(path))
        {
            string indexFile = Path.Combine(BundleFolder, "index.html");
            string? index = File.Exists(indexFile) ? File.ReadAllText(indexFile, Encoding.UTF8) : null;
            string nonce = StudioPage.MakeNonce();
            string html = StudioPage.Build(index, nonce, _theme, Loc.Locale);
            e.Response = Respond(Encoding.UTF8.GetBytes(html), 200, "OK", "text/html; charset=utf-8", StudioPage.BuildCsp(nonce));
        }
        else if (get && BundleFiles.Resolve(BundleFolder, path) is { } file)
        {
            e.Response = Respond(File.ReadAllBytes(file), 200, "OK", BundleFiles.ContentType(file), null);
        }
        else
        {
            e.Response = Respond([], 404, "Not Found", "text/plain", null);
        }
    }

    private CoreWebView2WebResourceResponse Respond(byte[] body, int status, string reason, string contentType, string? csp)
    {
        string headers = $"Content-Type: {contentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff";
        if (csp is not null)
        {
            headers += $"\r\nContent-Security-Policy: {csp}";
        }

        return _webEnvironment!.CreateWebResourceResponse(new MemoryStream(body), status, reason, headers);
    }

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? uri)
            && uri.Scheme == Uri.UriSchemeHttps
            && string.Equals(uri.Host, StudioPage.Host, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        e.Cancel = true;
        OpenExternal(e.Uri);
    }

    /// <summary>Opens http and https links in the default browser. Everything else is ignored.</summary>
    private static void OpenExternal(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme is "http" or "https")
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        }
    }

    private void ShowError(string title, string text, string linkText, string linkUrl, string hint)
    {
        Web.Visibility = Visibility.Collapsed;
        Start.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Visible;
        ErrorTitle.Text = title;
        ErrorText.Text = text;
        ErrorLink.Inlines.Clear();
        ErrorLink.Inlines.Add(linkText);
        _errorLinkUrl = linkUrl;
        ErrorHint.Text = hint;
    }

    private void OnErrorLinkClick(object sender, RoutedEventArgs e)
    {
        if (_errorLinkUrl is not null)
        {
            OpenExternal(_errorLinkUrl);
        }
    }

    // ----- messages to the web UI --------------------------------------------------------------------------------

    private void PostToWeb(string json)
    {
        if (Web.CoreWebView2 is { } core)
        {
            core.PostWebMessageAsJson(json);
        }
    }

    /// <summary>Called when a document was attached: init now, wait for <c>ready</c>, or reload the page for a fresh document.</summary>
    private void OnDocumentAttachedToWeb()
    {
        if (Web.CoreWebView2 is null)
        {
            return;
        }

        if (_pageInitialized)
        {
            // The page already holds another document: a reload gives a clean web UI that asks for init again.
            _pageInitialized = false;
            _webReceivedReady = false;
            Web.CoreWebView2.Reload();
        }
        else if (_webReceivedReady)
        {
            SendInit();
        }
    }

    private void SendInit()
    {
        if (_doc is not { } d)
        {
            return;
        }

        _webReceivedReady = false;
        _pageInitialized = true;
        PostToWeb(HostMessages.Init(d.Text, d.Version, d.Uri, _theme, Loc.Locale, _readOnly));
        PostHostState();
        foreach ((string uri, JsonElement p) in _diagnostics)
        {
            if (SameUri(uri, d.Uri))
            {
                PostToWeb(HostMessages.Notification("textDocument/publishDiagnostics", p));
            }
        }
    }

    /// <summary>
    /// Waits until the web UI wrote what the user typed in the last moment (its fields write after a short pause), so a save has it.
    /// A page that does not answer does not block the save.
    /// </summary>
    private async Task FlushWebAsync()
    {
        if (!_pageInitialized || _readOnly)
        {
            return;
        }

        if (_flush is null)
        {
            _flush = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            PostToWeb(HostMessages.Flush(++_flushId));
        }

        TaskCompletionSource flush = _flush;
        await Task.WhenAny(flush.Task, Task.Delay(TimeSpan.FromSeconds(1)));
        if (ReferenceEquals(_flush, flush))
        {
            _flush = null;
        }
    }

    // ----- messages from the web UI ------------------------------------------------------------------------------

    private async void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        WebMessage? msg = WebMessageParser.Parse(e.WebMessageAsJson);
        if (msg is null)
        {
            Trace.WriteLine("Studio: ignored an unknown webview message.");
            return;
        }

        try
        {
            switch (msg)
            {
                case ReadyMessage:
                    _webReceivedReady = true;
                    if (_doc is not null)
                    {
                        SendInit();
                    }

                    break;
                case ApplyEditsMessage a:
                    ApplyEdits(a);
                    break;
                case RpcMessage r:
                    await HandleRpcAsync(r);
                    break;
                case CancelRpcMessage c:
                    if (_webRequests.TryGetValue(c.Id.GetRawText(), out CancellationTokenSource? running))
                    {
                        running.Cancel();
                    }

                    break;
                case FlushedMessage f:
                    if (f.Id.ValueKind == JsonValueKind.Number && f.Id.TryGetInt32(out int flushed) && flushed == _flushId)
                    {
                        _flush?.TrySetResult();
                    }

                    break;
                case OpenFileMessage o:
                    OpenProjectFile(o.Path);
                    break;
                case PickFilesMessage p:
                    PostToWeb(HostMessages.RpcResult(p.Id, PickFiles(p)));
                    break;
                case RevealTextMessage t:
                    RevealText(t.Offset);
                    break;
                case LogMessage l:
                    Trace.WriteLine($"[studio {l.Level}] {l.Message}");
                    break;
                case HostKeyMessage k:
                    HandleHostKey(k.Action);
                    break;
                case HostCommandMessage c:
                    HandleHostCommand(c);
                    break;
                case HostDropMessage:
                    HandleDrop(e);
                    break;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException)
        {
            Trace.WriteLine($"Studio: message {msg.GetType().Name} failed: {ex.Message}");
        }
    }

    private void ApplyEdits(ApplyEditsMessage a)
    {
        if (_doc is not { } d)
        {
            return;
        }

        ApplyResult result = _readOnly ? ApplyResult.InvalidEdits : d.ApplyEdits(a.Version, a.Edits);
        if (result != ApplyResult.Applied)
        {
            // Stale version, bad offsets, nothing to change or a read-only file: tell the web UI the truth.
            PostToWeb(HostMessages.TextChanged(d.Text, d.Version));
        }

        // Edits that change nothing are done too: only a refused edit is sent again by the web UI.
        bool applied = result is ApplyResult.Applied or ApplyResult.NoChange;
        PostToWeb(new JsonObject { ["type"] = "editsResult", ["version"] = a.Version, ["applied"] = applied }.ToJsonString());
    }

    private async Task HandleRpcAsync(RpcMessage r)
    {
        if (_doc is not { } d)
        {
            PostToWeb(HostMessages.RpcError(r.Id, -32602, "No document is open."));
            return;
        }

        JsonNode? p = r.Params is { } pe ? JsonNode.Parse(pe.GetRawText()) : null;
        if (p is null)
        {
            p = new JsonObject();
        }

        if (p is JsonObject o && !o.ContainsKey("uri"))
        {
            o["uri"] = d.Uri;
        }

        bool tracked = r.Method is "installo/build" or "installo/test" or "installo/diff";
        if (tracked)
        {
            BeginProgress(Loc.T(r.Method == "installo/test" ? "testing" : "building"), r.Method == "installo/test");
        }

        string key = r.Id.GetRawText();
        using var cancel = new CancellationTokenSource();
        _webRequests[key] = cancel;

        // What the status bar says when the request is over: the result, never the last progress line.
        string? after = null;
        try
        {
            JsonElement result = await _server.RequestAsync(r.Method, p, cancel.Token);
            JsonNode? node = result.ValueKind == JsonValueKind.Undefined ? null : JsonNode.Parse(result.GetRawText());
            PostToWeb(HostMessages.RpcResult(r.Id, node));
            if (tracked)
            {
                after = StatusAfter(r.Method, result);
            }
        }
        catch (RpcException ex)
        {
            PostToWeb(HostMessages.RpcError(r.Id, ex.Code, ex.Message, ex.ErrorData));
            if (tracked)
            {
                after = ex.Code == -32800 ? Loc.T("ready") : Loc.T("operationFailed", r.Method["installo/".Length..], ex.Message);
            }
        }
        catch (OperationCanceledException)
        {
            // Cancelled before the request reached the server.
            PostToWeb(HostMessages.RpcError(r.Id, -32800, "The request was cancelled."));
        }
        finally
        {
            // A reloaded page counts its ids from 1 again: remove only our own entry.
            if (_webRequests.TryGetValue(key, out CancellationTokenSource? mine) && ReferenceEquals(mine, cancel))
            {
                _webRequests.Remove(key);
            }

            if (tracked)
            {
                EndProgress();
                SetStatus(after ?? Loc.T("ready"));
            }
        }
    }

    private void OpenProjectFile(string relative)
    {
        if (_doc is not { } d)
        {
            return;
        }

        string target = Path.GetFullPath(relative, d.Folder);
        if (Directory.Exists(target))
        {
            ExplorerLauncher.OpenFolder(target);
        }
        else if (File.Exists(target))
        {
            // Only documents and images open with their program. Anything else (an exe, a script) is shown in Explorer, never run.
            if (SafeOpenExtensions.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase))
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            else
            {
                ExplorerLauncher.Select(target);
            }
        }
    }

    private JsonNode PickFiles(PickFilesMessage p)
    {
        var result = new JsonArray();
        if (_doc is not { } d)
        {
            return result;
        }

        string[] picked;
        if (p.Folder)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { InitialDirectory = d.Folder, Multiselect = p.Multiple };
            picked = dialog.ShowDialog(this) == true ? dialog.FolderNames : [];
        }
        else
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { InitialDirectory = d.Folder, Multiselect = p.Multiple };
            if (FileDialogFilter.FromExtensions(p.Accept) is { } filter)
            {
                dialog.Filter = filter;
            }

            picked = dialog.ShowDialog(this) == true ? dialog.FileNames : [];
        }

        foreach (string path in picked)
        {
            string rel = Path.GetRelativePath(d.Folder, path).Replace('\\', '/');
            result.Add(rel.Length == 0 ? "." : rel);
        }

        return result;
    }

    private void RevealText(int offset)
    {
        if (_doc is not { } d)
        {
            return;
        }

        (int line, int column) = TextPositions.LineAndColumn(d.Text, offset);
        SetStatus(Loc.T("revealText", line, column));
    }

    /// <summary>The commands the command bar of the web UI may ask for. The same names are accepted by the parser.</summary>
    private static readonly string[] AnnouncedCommands =
        ["new", "open", "save", "saveAs", "close", "undo", "redo", "diff", "preview", "restartServer", "exit", "autoSave", "openRecent", "clearRecent"];

    /// <summary>Tells the web UI which commands it can use, whether auto save is on, and the recent projects.</summary>
    private void PostHostState() =>
        PostToWeb(HostMessages.HostState(AnnouncedCommands, _settings.AutoSave, _recent.Items));

    private void HandleHostKey(string action) => RunHostCommand(action, null, null);

    private void HandleHostCommand(HostCommandMessage c) => RunHostCommand(c.Action, c.Path, c.Value);

    private void RunHostCommand(string action, string? path, bool? value)
    {
        switch (action)
        {
            case "undo":
                _ = _doc?.Undo();
                break;
            case "redo":
                _ = _doc?.Redo();
                break;
            case "save":
                _ = SaveAsync();
                break;
            case "saveAs":
                _ = SaveAsAsync();
                break;
            case "close":
                CloseDocument();
                break;
            case "open":
                _ = OpenDialogAsync();
                break;
            case "new":
                _ = NewProjectAsync();
                break;
            case "diff":
                if (_operation is null)
                {
                    _ = DiffAsync();
                }

                break;
            case "preview":
                if (_operation is null)
                {
                    _ = PreviewAsync();
                }

                break;
            case "restartServer":
                _ = _server.RestartAsync();
                break;
            case "exit":
                Close();
                break;
            case "autoSave" when value is { } on:
                _settings.SetAutoSave(on);
                _autoSaver.Enabled = on;
                _autoSaver.Flush();
                PostHostState();
                break;
            case "openRecent" when path is not null && _recent.Items.Contains(path, StringComparer.OrdinalIgnoreCase):
                _ = OpenPathAsync(path);
                break;
            case "clearRecent":
                _recent.Clear();
                Start.SetRecent(_recent.Items);
                PostHostState();
                break;
        }
    }

    private void HandleDrop(CoreWebView2WebMessageReceivedEventArgs e)
    {
        foreach (object obj in e.AdditionalObjects)
        {
            if (obj is CoreWebView2File { Path: { } path } && IsProjectFile(path))
            {
                _ = OpenPathAsync(path);
                return;
            }
        }
    }

    // ----- server notifications ----------------------------------------------------------------------------------

    private static bool SameUri(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Uri.TryCreate(a, UriKind.Absolute, out Uri? ua) && Uri.TryCreate(b, UriKind.Absolute, out Uri? ub) && ua == ub;
    }

    private void OnServerNotification(string method, JsonElement? p)
    {
        if (method == "textDocument/publishDiagnostics" && p is { } pd && pd.TryGetProperty("uri", out JsonElement uriEl) && uriEl.GetString() is { } uri)
        {
            _diagnostics[uri] = pd;
            if (_doc is not { } d || !SameUri(uri, d.Uri))
            {
                return;
            }
        }
        else if (method == "installo/progress" && p is { } pp)
        {
            ShowServerProgress(pp);
        }

        PostToWeb(HostMessages.Notification(method, p));
    }

    private void OnServerState(ServerState state, string detail)
    {
        ServerText.Text = state switch
        {
            ServerState.Starting => Loc.T("serverStarting"),
            ServerState.Running => Loc.T("serverRunning"),
            ServerState.Restarting => Loc.T("serverRestarting"),
            ServerState.Failed => detail == "installo not found" ? Loc.T("serverMissing") : Loc.T("serverFailed", detail),
            _ => string.Empty,
        };
    }
}
