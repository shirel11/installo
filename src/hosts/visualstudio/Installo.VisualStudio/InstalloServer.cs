using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Newtonsoft.Json.Linq;
using StreamJsonRpc;

namespace Installo.VisualStudio
{
    /// <summary>
    /// The one place that talks to <c>installo serve</c>.
    /// <para>
    /// Choice of transport: requests go through the JSON-RPC connection of the Visual Studio LSP client
    /// (<c>ILanguageClientCustomMessage2.AttachForCustomMessageAsync</c> hands us its <see cref="JsonRpc"/>), so the visual
    /// editor, the commands and the text editor share ONE server process that already knows the unsaved text of every open
    /// document (didOpen / didChange). When the LSP client is not running (no installo file is open as text, for
    /// example a command from Solution Explorer), a private <c>installo serve --stdio</c> process is started on demand and
    /// the requests carry the text of the open buffer explicitly.
    /// </para>
    /// </summary>
    internal static class InstalloServer
    {
        private static readonly object Gate = new object();
        private static readonly ConcurrentDictionary<string, JArray> Diagnostics = new ConcurrentDictionary<string, JArray>(StringComparer.OrdinalIgnoreCase);
        private static JsonRpc? _lspRpc;
        private static TaskCompletionSource<JsonRpc> _lspReady = NewReady();
        private static PrivateServer? _private;

        /// <summary>Raised for server notifications (<c>installo/progress</c>, <c>textDocument/publishDiagnostics</c>). May be raised on any thread.</summary>
        public static event Action<string, JToken?>? Notification;

        /// <summary>The MSI produced by the last successful build in this session.</summary>
        public static string? LastMsiPath { get; set; }

        /// <summary>True when the LSP client connection is up.</summary>
        public static bool LspConnected => _lspRpc != null;

        private static TaskCompletionSource<JsonRpc> NewReady()
        {
            return new TaskCompletionSource<JsonRpc>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        /// <summary>Called by the language client when its JSON-RPC connection is established.</summary>
        public static void AttachLsp(JsonRpc rpc)
        {
            lock (Gate)
            {
                _lspRpc = rpc;
                _lspReady.TrySetResult(rpc);
            }

            rpc.Disconnected += (s, e) => DetachLsp(rpc);
            _ = CheckVersionAsync(rpc);
        }

        /// <summary>Called when the LSP connection is gone (server stopped or restarted).</summary>
        public static void DetachLsp(JsonRpc rpc)
        {
            lock (Gate)
            {
                if (ReferenceEquals(_lspRpc, rpc))
                {
                    _lspRpc = null;
                    _lspReady = NewReady();
                }
            }

            Diagnostics.Clear();
        }

        /// <summary>Records and forwards a server notification.</summary>
        public static void RaiseNotification(string method, JToken? parameters)
        {
            if (method == "textDocument/publishDiagnostics" && parameters is JObject o && (string?)o["uri"] is string uri && o["diagnostics"] is JArray d)
            {
                Diagnostics[Canonical(uri)] = d;
            }

            try
            {
                Notification?.Invoke(method, parameters);
            }
            catch (Exception ex)
            {
                InstalloLog.Write("Notification handler failed: " + ex.Message);
            }
        }

        /// <summary>The last diagnostics (LSP array) published for a document URI.</summary>
        public static JArray? KnownDiagnostics(string uri)
        {
            return Diagnostics.TryGetValue(Canonical(uri), out var d) ? d : null;
        }

        private static string Canonical(string uri)
        {
            var s = uri.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ? uri.Substring(5).TrimStart('/') : uri;
            try
            {
                s = Uri.UnescapeDataString(s);
            }
            catch (UriFormatException)
            {
            }

            return s.Replace('\\', '/').ToLowerInvariant();
        }

        private static async Task CheckVersionAsync(JsonRpc rpc)
        {
            try
            {
                var r = await rpc.InvokeWithParameterObjectAsync<JToken>("installo/version", new JObject { ["protocolVersion"] = Protocol.ServerProtocolVersion }).ConfigureAwait(false);
                InstalloLog.Write("Server protocol version: " + ((string?)r?["protocolVersion"] ?? "unknown") + " (client " + Protocol.ServerProtocolVersion + ")");
            }
            catch (Exception ex)
            {
                InstalloLog.Write("Server version check failed: " + ex.Message);
            }
        }

        /// <summary>Finds the server command (option, PATH, known install folders, and for an opted in developer the repository build).</summary>
        public static async Task<ServerCommand?> ResolveAsync()
        {
            var setting = await ServerSettings.GetServerPathAsync().ConfigureAwait(false);
            var roots = await ServerSettings.GetSearchRootsAsync().ConfigureAwait(false);
            var known = ServerResolver.KnownInstallPaths(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            return ServerResolver.ForDisk().Resolve(setting, Environment.GetEnvironmentVariable("PATH"), ServerResolver.RepoSearchRoots(roots, Environment.GetEnvironmentVariable(ServerResolver.DeveloperVariable)), known);
        }

        /// <summary>Tells the user (once per attempt) that the server was not found.</summary>
        public static async Task ReportNotFoundAsync()
        {
            var setting = await ServerSettings.GetServerPathAsync().ConfigureAwait(false);
            var why = string.IsNullOrWhiteSpace(setting)
                ? "Could not find the installo tool on PATH."
                : "The file in the Installo > Server path option does not exist: " + setting;
            InstalloLog.Write(why + " Diagnostics, hover, completion and the Installo commands are off until it is installed (https://github.com/shirel11/installo/blob/main/docs/getting-started.md).");
            if (!string.IsNullOrWhiteSpace(setting))
            {
                await InstalloLog.ShowMessageAsync("Installo: " + why + "\n\nFix or clear Tools > Options > Installo > General > Server path.").ConfigureAwait(false);
                return;
            }

            InstalloLog.Write("Install it with: " + ServerResolver.InstallCommand);
            var copy = await InstalloLog.AskAsync(
                "Installo: " + why + "\n\nInstall it from a terminal with:\n    " + ServerResolver.InstallCommand +
                "\nthen run Extensions > Installo > Restart language server. Installo Studio also brings its own copy.\n\nCopy the command to the clipboard?").ConfigureAwait(false);
            if (copy)
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                System.Windows.Clipboard.SetText(ServerResolver.InstallCommand);
            }
        }

        /// <summary>
        /// Sends a request. Uses the LSP client connection when it is up (or comes up within a few seconds),
        /// otherwise a private server process. <paramref name="text"/> overrides the document text when the private process is used.
        /// </summary>
        public static async Task<JToken?> RequestAsync(string method, JToken parameters, string? text = null, CancellationToken ct = default)
        {
            var rpc = _lspRpc;
            if (rpc == null)
            {
                var ready = _lspReady.Task;
                var done = await Task.WhenAny(ready, Task.Delay(TimeSpan.FromSeconds(3), ct)).ConfigureAwait(false);
                rpc = done == ready ? await ready.ConfigureAwait(false) : null;
            }

            if (rpc != null)
            {
                return await InvokeAsync(rpc, method, parameters, ct).ConfigureAwait(false);
            }

            var priv = await GetPrivateAsync().ConfigureAwait(false);
            if (priv == null)
            {
                throw new RpcException(Protocol.MethodNotFound, "The Installo language server is not running.");
            }

            if (text != null && parameters is JObject o && o["text"] == null)
            {
                o = (JObject)o.DeepClone();
                o["text"] = text;
                parameters = o;
            }

            return await InvokeAsync(priv.Rpc, method, parameters, ct).ConfigureAwait(false);
        }

        private static async Task<JToken?> InvokeAsync(JsonRpc rpc, string method, JToken parameters, CancellationToken ct)
        {
            try
            {
                return await rpc.InvokeWithParameterObjectAsync<JToken>(method, parameters, ct).ConfigureAwait(false);
            }
            catch (RemoteInvocationException ex)
            {
                throw new RpcException(ex.ErrorCode, ex.Message, ex.ErrorData as JToken);
            }
            catch (ConnectionLostException ex)
            {
                throw new RpcException(Protocol.MethodNotFound, "The Installo language server stopped: " + ex.Message);
            }
            catch (ObjectDisposedException ex)
            {
                throw new RpcException(Protocol.MethodNotFound, "The Installo language server stopped: " + ex.Message);
            }
        }

        private static async Task<PrivateServer?> GetPrivateAsync()
        {
            var existing = _private;
            if (existing != null && existing.IsAlive)
            {
                return existing;
            }

            var cmd = await ResolveAsync().ConfigureAwait(false);
            if (cmd == null)
            {
                await ReportNotFoundAsync().ConfigureAwait(false);
                return null;
            }

            var started = await PrivateServer.StartAsync(cmd).ConfigureAwait(false);
            _private = started;
            return started;
        }

        /// <summary>Stops the private process (the LSP client is stopped by the language client itself).</summary>
        public static void StopPrivate()
        {
            var p = _private;
            _private = null;
            p?.Dispose();
        }

        /// <summary>Quotes arguments for a command line.</summary>
        public static string JoinArguments(IEnumerable<string> args)
        {
            return string.Join(" ", args.Select(a => a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\""));
        }

        /// <summary>A private <c>installo serve --stdio</c> process driven with StreamJsonRpc.</summary>
        private sealed class PrivateServer : IDisposable
        {
            private readonly Process _process;

            private PrivateServer(Process process, JsonRpc rpc)
            {
                _process = process;
                Rpc = rpc;
            }

            public JsonRpc Rpc { get; }

            public bool IsAlive
            {
                get
                {
                    try
                    {
                        return !_process.HasExited && !Rpc.IsDisposed;
                    }
                    catch (InvalidOperationException)
                    {
                        return false;
                    }
                }
            }

            public static async Task<PrivateServer?> StartAsync(ServerCommand cmd)
            {
                var psi = new ProcessStartInfo
                {
                    FileName = cmd.Command,
                    Arguments = JoinArguments(cmd.ServeArguments()),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                };
                InstalloLog.Write("Starting a private server for commands: " + cmd.Command + " " + psi.Arguments + " (" + cmd.Source + ")");
                var process = new Process { StartInfo = psi };
                process.ErrorDataReceived += (s, e) =>
                {
                    if (!string.IsNullOrEmpty(e.Data))
                    {
                        InstalloLog.Write(e.Data!);
                    }
                };
                try
                {
                    process.Start();
                }
                catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
                {
                    InstalloLog.Write("The server failed to start: " + ex.Message);
                    return null;
                }

                process.BeginErrorReadLine();
                var handler = new HeaderDelimitedMessageHandler(process.StandardInput.BaseStream, process.StandardOutput.BaseStream, new JsonMessageFormatter());
                var rpc = new JsonRpc(handler);
                rpc.AddLocalRpcTarget(new PrivateNotificationTarget(), new JsonRpcTargetOptions { NotifyClientOfEvents = false });
                rpc.StartListening();
                try
                {
                    await rpc.InvokeWithParameterObjectAsync<JToken>("initialize", new JObject
                    {
                        ["processId"] = Process.GetCurrentProcess().Id,
                        ["rootUri"] = null,
                        ["capabilities"] = new JObject(),
                        ["initializationOptions"] = new JObject { ["protocolVersion"] = Protocol.ServerProtocolVersion },
                    }).ConfigureAwait(false);
                    await rpc.NotifyWithParameterObjectAsync("initialized", new JObject()).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    InstalloLog.Write("The server did not initialize: " + ex.Message);
                    try
                    {
                        process.Kill();
                    }
                    catch (InvalidOperationException)
                    {
                    }

                    return null;
                }

                return new PrivateServer(process, rpc);
            }

            public void Dispose()
            {
                try
                {
                    Rpc.Dispose();
                    if (!_process.HasExited)
                    {
                        _process.Kill();
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException || ex is System.ComponentModel.Win32Exception)
                {
                }
            }
        }
    }

    /// <summary>Receives server notifications on a JSON-RPC connection.</summary>
    internal class NotificationTarget
    {
        /// <summary>Progress of a long operation.</summary>
        [JsonRpcMethod("installo/progress", UseSingleObjectParameterDeserialization = true)]
        public void OnProgress(JToken arg)
        {
            InstalloServer.RaiseNotification("installo/progress", arg);
        }
    }

    /// <summary>
    /// Notification target of the private server process, which also sends diagnostics. (The LSP client gets <see cref="NotificationTarget"/>
    /// only: it already handles <c>publishDiagnostics</c> itself, and a second handler for the same method would conflict.)
    /// </summary>
    internal sealed class PrivateNotificationTarget : NotificationTarget
    {
        /// <summary>Diagnostics of a document.</summary>
        [JsonRpcMethod("textDocument/publishDiagnostics", UseSingleObjectParameterDeserialization = true)]
        public void OnDiagnostics(JToken arg)
        {
            InstalloServer.RaiseNotification("textDocument/publishDiagnostics", arg);
        }
    }

    /// <summary>Reads the options and the places to search for the server.</summary>
    internal static class ServerSettings
    {
        /// <summary>The <c>Server path</c> option, or an empty string.</summary>
        public static async Task<string> GetServerPathAsync()
        {
            var package = await EnsurePackageAsync().ConfigureAwait(false);
            if (package == null)
            {
                return string.Empty;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            return ((OptionsPage)package.GetDialogPage(typeof(OptionsPage))).ServerPath ?? string.Empty;
        }

        /// <summary>The solution folder and the folders of the open installo documents.</summary>
        public static async Task<IReadOnlyList<string>> GetSearchRootsAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var roots = new List<string>();
            if (Package.GetGlobalService(typeof(SVsSolution)) is IVsSolution solution
                && ErrorHandler.Succeeded(solution.GetSolutionInfo(out var dir, out _, out _))
                && !string.IsNullOrEmpty(dir))
            {
                roots.Add(dir);
            }

            var active = ProjectLocator.ActiveDocumentPath();
            if (!string.IsNullOrEmpty(active))
            {
                roots.Add(Path.GetDirectoryName(active)!);
            }

            return roots;
        }

        /// <summary>Loads the package if the language client started first.</summary>
        public static async Task<InstalloPackage?> EnsurePackageAsync()
        {
            if (InstalloPackage.Instance != null)
            {
                return InstalloPackage.Instance;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (Package.GetGlobalService(typeof(SVsShell)) is IVsShell shell)
            {
                var guid = new Guid(PackageGuids.Package);
                shell.LoadPackage(ref guid, out _);
            }

            return InstalloPackage.Instance;
        }
    }
}


