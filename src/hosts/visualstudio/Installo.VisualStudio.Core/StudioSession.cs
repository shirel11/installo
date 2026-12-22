using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;

namespace Installo.VisualStudio.Core
{
    /// <summary>An error answered by the language server (or by the host when there is none).</summary>
    public sealed class RpcException : Exception
    {
        /// <summary>Creates the exception.</summary>
        public RpcException(int code, string message, JToken? errorData = null)
            : base(message)
        {
            Code = code;
            ErrorData = errorData;
        }

        /// <summary>The JSON-RPC error code.</summary>
        public int Code { get; }

        /// <summary>The <c>error.data</c> of the answer, or null when the server sent none.</summary>
        public JToken? ErrorData { get; }
    }

    /// <summary>What the Studio session needs from Visual Studio. Everything here is faked in the unit tests.</summary>
    public interface IStudioHostServices
    {
        /// <summary>Posts a message to the web UI. May be called from any thread.</summary>
        void Post(JObject message);

        /// <summary>
        /// Sends a request to <c>installo serve</c>. Throws <see cref="RpcException"/> on a JSON-RPC error (-32601 when there is no server) and
        /// <see cref="OperationCanceledException"/> when <paramref name="cancellationToken"/> cancelled it.
        /// </summary>
        Task<JToken?> RequestAsync(string method, JToken parameters, CancellationToken cancellationToken);

        /// <summary>Writes a line to the Installo output pane.</summary>
        void Log(string line);

        /// <summary>Opens a file or reveals a folder in the IDE. Returns false when it does not exist.</summary>
        Task<bool> OpenPathAsync(string fullPath);

        /// <summary>Shows a native picker, for files limited to the extensions in <paramref name="accept"/> (empty: all files). Returns the full paths chosen (empty when cancelled).</summary>
        Task<IReadOnlyList<string>> PickAsync(string kind, bool multiple, string baseFolder, IReadOnlyList<string> accept);

        /// <summary>Shows the text editor of the document at an offset.</summary>
        void RevealText(int offset);

        /// <summary>The current IDE theme.</summary>
        ThemeMessage CurrentTheme();

        /// <summary>The UI locale, <c>en</c> or <c>he</c>.</summary>
        string Locale { get; }

        /// <summary>The last diagnostics (LSP array) the server published for a document URI, or null.</summary>
        JArray? KnownDiagnostics(string uri);
    }

    /// <summary>
    /// One open Studio editor: the host side of the message contract (docs/studio-host-protocol.md),
    /// on top of a shared document buffer and the host services.
    /// </summary>
    public sealed class StudioSession : IDisposable
    {
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> StartRequests =
            new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Asks the next Studio editor opened on <paramref name="documentUri"/> to start the onboarding wizard on
        /// <paramref name="project"/> (a solution or project file, relative to the YAML folder). Used once, then forgotten.
        /// </summary>
        public static void RequestStart(string documentUri, string project)
        {
            StartRequests[documentUri] = project;
        }

        private readonly IDocumentBuffer _buffer;
        private readonly IStudioHostServices _host;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource> _requests =
            new System.Collections.Concurrent.ConcurrentDictionary<string, CancellationTokenSource>();
        private TaskCompletionSource<bool>? _flushed;
        private int _flushId;
        private bool _disposed;

        /// <summary>Creates a session and starts listening to buffer changes.</summary>
        public StudioSession(IDocumentBuffer buffer, IStudioHostServices host)
        {
            _buffer = buffer;
            _host = host;
            _buffer.Changed += OnBufferChanged;
        }

        /// <summary>
        /// Asks the web UI to write what the user typed in the last moment (its fields write after a short pause) and waits for it, at most
        /// <paramref name="timeout"/>: a page that does not answer must not block a save.
        /// </summary>
        public async Task FlushAsync(TimeSpan timeout)
        {
            var flushed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _flushed = flushed;
            _host.Post(new JObject { ["type"] = "flush", ["id"] = ++_flushId });
            await Task.WhenAny(flushed.Task, Task.Delay(timeout)).ConfigureAwait(false);
        }

        /// <summary>Handles one raw message from the web UI. Never throws.</summary>
        public async Task HandleAsync(string? json)
        {
            if (_disposed)
            {
                return;
            }

            var msg = Protocol.Parse(json);
            if (msg == null)
            {
                var preview = json == null ? "null" : (json.Length > 200 ? json.Substring(0, 200) : json);
                _host.Log("Studio: ignored an unknown webview message: " + preview);
                return;
            }

            try
            {
                switch (msg.Type)
                {
                    case WebMessageType.Ready:
                        OnReady();
                        break;
                    case WebMessageType.ApplyEdits:
                        OnApplyEdits(msg);
                        break;
                    case WebMessageType.Rpc:
                        await OnRpcAsync(msg).ConfigureAwait(false);
                        break;
                    case WebMessageType.CancelRpc:
                        if (_requests.TryGetValue(KeyOf(msg.Id), out var running))
                        {
                            running.Cancel();
                        }

                        break;
                    case WebMessageType.Flushed:
                        if (KeyOf(msg.Id) == KeyOf(_flushId))
                        {
                            _flushed?.TrySetResult(true);
                        }

                        break;
                    case WebMessageType.OpenFile:
                        await OnOpenFileAsync(msg.Path).ConfigureAwait(false);
                        break;
                    case WebMessageType.PickFiles:
                        await OnPickFilesAsync(msg).ConfigureAwait(false);
                        break;
                    case WebMessageType.RevealText:
                        _host.RevealText(msg.Offset);
                        break;
                    case WebMessageType.Log:
                        _host.Log("[studio " + msg.Level + "] " + msg.Message);
                        break;
                }
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                _host.Log("Studio: error while handling '" + msg.Type + "': " + ex.Message);
            }
        }

        /// <summary>Tells the web UI the IDE theme changed.</summary>
        public void OnThemeChanged()
        {
            _host.Post(new JObject { ["type"] = "theme", ["theme"] = _host.CurrentTheme().ToJson() });
        }

        /// <summary>Forwards a server notification (diagnostics of this document, or any <c>installo/progress</c>) to the web UI.</summary>
        public void OnServerNotification(string method, JToken? parameters)
        {
            if (method == "textDocument/publishDiagnostics")
            {
                var uri = (string?)parameters?["uri"];
                if (!UriEquals(uri, _buffer.Uri))
                {
                    return;
                }
            }

            _host.Post(new JObject { ["type"] = "notification", ["method"] = method, ["params"] = parameters ?? JValue.CreateNull() });
        }

        /// <summary>Compares two document URIs ignoring case of the drive letter and the escaping of the colon.</summary>
        public static bool UriEquals(string? a, string? b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
            {
                return false;
            }

            return string.Equals(Canonical(a!), Canonical(b!), StringComparison.OrdinalIgnoreCase);
        }

        private static string Canonical(string uri)
        {
            // VS and the server escape the drive colon differently (c%3A vs C:), so compare the unescaped path.
            var s = uri;
            if (s.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(5).TrimStart('/');
            }

            try
            {
                s = Uri.UnescapeDataString(s);
            }
            catch (UriFormatException)
            {
            }

            return s.Replace('\\', '/');
        }
        private void OnBufferChanged(object? sender, EventArgs e)
        {
            SendText();
        }

        private void SendText()
        {
            _host.Post(new JObject { ["type"] = "textChanged", ["text"] = _buffer.Text, ["version"] = _buffer.Version });
        }

        private void OnReady()
        {
            var init = new JObject
            {
                ["type"] = "init",
                ["text"] = _buffer.Text,
                ["version"] = _buffer.Version,
                ["uri"] = _buffer.Uri,
                ["theme"] = _host.CurrentTheme().ToJson(),
                ["locale"] = _host.Locale,
                ["readOnly"] = _buffer.IsReadOnly,
            };
            if (StartRequests.TryRemove(_buffer.Uri, out var startProject))
            {
                init["startProject"] = startProject;
            }

            _host.Post(init);

            var known = _host.KnownDiagnostics(_buffer.Uri);
            if (known != null && known.Count > 0)
            {
                _host.Post(new JObject
                {
                    ["type"] = "notification",
                    ["method"] = "textDocument/publishDiagnostics",
                    ["params"] = new JObject { ["uri"] = _buffer.Uri, ["diagnostics"] = known },
                });
            }
        }

        private void OnApplyEdits(WebMessage msg)
        {
            var result = EditApplier.Apply(_buffer, msg.Version, msg.Edits);
            if (result != EditResult.Applied)
            {
                if (result == EditResult.InvalidRange || result == EditResult.Rejected)
                {
                    _host.Log("Studio: applyEdits " + result + " (version " + msg.Version + ").");
                }

                // Stale version, bad offsets or a refused edit: tell the web UI the truth.
                SendText();
            }

            // On success the buffer's Changed event already sent textChanged.
            _host.Post(new JObject { ["type"] = "editsResult", ["version"] = msg.Version, ["applied"] = result == EditResult.Applied });
        }

        private static string KeyOf(JToken? id) => (id ?? JValue.CreateNull()).ToString(Newtonsoft.Json.Formatting.None);

        private async Task OnRpcAsync(WebMessage msg)
        {
            JToken parameters = msg.Params ?? new JObject();
            if (parameters is JObject obj && obj["uri"] == null)
            {
                obj = (JObject)obj.DeepClone();
                obj["uri"] = _buffer.Uri;
                parameters = obj;
            }

            JObject reply;
            var key = KeyOf(msg.Id);
            var cancel = new CancellationTokenSource();
            _requests[key] = cancel;
            try
            {
                var result = await _host.RequestAsync(msg.Method, parameters, cancel.Token).ConfigureAwait(false);
                reply = new JObject { ["type"] = "rpcResult", ["id"] = msg.Id, ["result"] = result ?? JValue.CreateNull() };
            }
            catch (RpcException ex)
            {
                reply = ErrorReply(msg.Id, ex.Code, ex.Message, ex.ErrorData);
            }
            catch (OperationCanceledException)
            {
                reply = ErrorReply(msg.Id, Protocol.RequestCancelled, "The request was cancelled.");
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                reply = ErrorReply(msg.Id, Protocol.MethodNotFound, ex.Message);
            }
            finally
            {
                // A reloaded page counts its ids from 1 again: remove only our own entry. Not disposed: a late cancel must not throw.
                ((ICollection<KeyValuePair<string, CancellationTokenSource>>)_requests).Remove(new KeyValuePair<string, CancellationTokenSource>(key, cancel));
            }

            _host.Post(reply);
        }

        private static JObject ErrorReply(JToken? id, int code, string message, JToken? data = null)
        {
            var error = new JObject { ["code"] = code, ["message"] = message };
            if (data != null)
            {
                error["data"] = data;
            }

            return new JObject { ["type"] = "rpcResult", ["id"] = id, ["error"] = error };
        }

        private string FolderOfDocument()
        {
            return string.IsNullOrEmpty(_buffer.FilePath) ? Directory.GetCurrentDirectory() : (Path.GetDirectoryName(_buffer.FilePath) ?? Directory.GetCurrentDirectory());
        }

        private async Task OnOpenFileAsync(string relative)
        {
            string target;
            try
            {
                target = Path.GetFullPath(Path.Combine(FolderOfDocument(), relative));
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                _host.Log("Studio: invalid path in openFile: " + relative);
                return;
            }

            if (!await _host.OpenPathAsync(target).ConfigureAwait(false))
            {
                _host.Log("Studio: file not found: " + relative);
            }
        }

        private async Task OnPickFilesAsync(WebMessage msg)
        {
            var baseFolder = FolderOfDocument();
            var picked = await _host.PickAsync(msg.Kind, msg.Multiple, baseFolder, msg.Accept).ConfigureAwait(false);
            var result = new JArray(picked.Select(p => (object)PathUtil.RelativeTo(baseFolder, p)));
            _host.Post(new JObject { ["type"] = "rpcResult", ["id"] = msg.Id, ["result"] = result });
        }

        /// <summary>Stops listening to the buffer.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _buffer.Changed -= OnBufferChanged;
        }
    }

    /// <summary>Small path helpers.</summary>
    public static class PathUtil
    {
        /// <summary>The path of <paramref name="full"/> relative to <paramref name="baseFolder"/>, with forward slashes; <c>.</c> for the folder itself.</summary>
        public static string RelativeTo(string baseFolder, string full)
        {
            var b = Path.GetFullPath(baseFolder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var f = Path.GetFullPath(full);
            var fSlash = f.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (string.Equals(fSlash, b, StringComparison.OrdinalIgnoreCase))
            {
                return ".";
            }

            // A folder that is an ancestor of the base must end with a separator, or the relative path walks up and back down.
            var target = b.StartsWith(fSlash, StringComparison.OrdinalIgnoreCase) ? fSlash : f;
            var rel = new Uri(b).MakeRelativeUri(new Uri(target)).ToString();
            return Uri.UnescapeDataString(rel).TrimEnd('/');
        }
    }
}



namespace Installo.VisualStudio.Core
{
    /// <summary>Recognizes installo project files.</summary>
    public static class InstalloFiles
    {
        /// <summary>True for <c>installo.yaml</c> and <c>*.installo.yaml</c> (any folder, any case).</summary>
        public static bool IsInstalloYaml(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            string name;
            try
            {
                name = Path.GetFileName(path);
            }
            catch (ArgumentException)
            {
                return false;
            }

            return name.Equals("installo.yaml", StringComparison.OrdinalIgnoreCase)
                || (name.Length > ".installo.yaml".Length && name.EndsWith(".installo.yaml", StringComparison.OrdinalIgnoreCase));
        }
    }
}
