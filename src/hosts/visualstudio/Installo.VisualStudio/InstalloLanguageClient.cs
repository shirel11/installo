using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio.LanguageServer.Client;
using Microsoft.VisualStudio.Threading;
using Microsoft.VisualStudio.Utilities;
using Newtonsoft.Json.Linq;
using StreamJsonRpc;

namespace Installo.VisualStudio
{
    /// <summary>Content type definitions. The content type derives from the LSP "code remote" type so the language client can attach.</summary>
    internal static class ContentTypeDefinitions
    {
        [Export]
        [Name(InstalloContentType.Name)]
        [BaseDefinition(CodeRemoteContentDefinition.CodeRemoteContentTypeName)]
#pragma warning disable CS0649 // MEF assigns nothing: the field only carries the attributes
        internal static ContentTypeDefinition? InstalloYamlContentType;
#pragma warning restore CS0649
    }

    /// <summary>
    /// Language support in the normal text editor: starts <c>installo serve --stdio</c> through the Visual Studio LSP client.
    /// Diagnostics (with codes and the help link from <c>codeDescription.href</c>) go to the Error List, hover and completion
    /// work in the editor. Custom <c>installo/*</c> requests use the JSON-RPC connection handed over in
    /// <see cref="AttachForCustomMessageAsync"/>.
    /// </summary>
    [ContentType(InstalloContentType.Name)]
    [Export(typeof(ILanguageClient))]
    [RunOnContext(RunningContext.RunOnHost)]
    internal sealed class InstalloLanguageClient : ILanguageClient, ILanguageClientCustomMessage2
    {
        private Process? _process;
        private JsonRpc? _rpc;

        /// <summary>The display name of the client.</summary>
        public string Name => "Installo";

        /// <summary>No configuration sections are pulled.</summary>
        public IEnumerable<string>? ConfigurationSections => null;

        /// <summary>The protocol version, checked by the server (a different major version is refused).</summary>
        public object InitializationOptions => new JObject { ["protocolVersion"] = Protocol.ServerProtocolVersion };

        /// <summary>No files to watch.</summary>
        public IEnumerable<string>? FilesToWatch => null;

        /// <summary>Failures are written to the Installo output pane instead.</summary>
        public bool ShowNotificationOnInitializeFailed => false;

        /// <summary>Server to client notifications that VS does not know (<c>installo/progress</c>) are delivered to this object.</summary>
        public object CustomMessageTarget { get; } = new NotificationTarget();

        /// <summary>Intercepts <c>textDocument/publishDiagnostics</c> so the visual editor can show the same problems as the Error List.</summary>
        public object MiddleLayer { get; } = new DiagnosticsMiddleLayer();

        /// <summary>Raised to start the server.</summary>
        public event AsyncEventHandler<EventArgs>? StartAsync;

        /// <summary>Raised to stop the server.</summary>
        public event AsyncEventHandler<EventArgs>? StopAsync;

        /// <summary>Called by Visual Studio when the content type is first used.</summary>
        public async Task OnLoadedAsync()
        {
            var start = StartAsync;
            if (start != null)
            {
                await start.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
            }
        }

        /// <summary>Starts the server process and hands its pipes to Visual Studio.</summary>
        public async Task<Connection?> ActivateAsync(CancellationToken token)
        {
            await Task.Yield();
            var cmd = await InstalloServer.ResolveAsync().ConfigureAwait(false);
            if (cmd == null)
            {
                await InstalloServer.ReportNotFoundAsync().ConfigureAwait(false);
                return null;
            }

            var psi = new ProcessStartInfo
            {
                FileName = cmd.Command,
                Arguments = InstalloServer.JoinArguments(cmd.ServeArguments()),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            InstalloLog.Write("Starting: " + cmd.Command + " " + psi.Arguments + " (" + cmd.Source + ")");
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
                if (!process.Start())
                {
                    return null;
                }
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception || ex is InvalidOperationException)
            {
                InstalloLog.Write("The language server failed to start: " + ex.Message);
                await InstalloLog.ShowMessageAsync("Installo: the language server failed to start.\n\n" + ex.Message).ConfigureAwait(false);
                return null;
            }

            process.BeginErrorReadLine();
            _process = process;
            return new Connection(process.StandardOutput.BaseStream, process.StandardInput.BaseStream);
        }

        /// <summary>Called after the server answered <c>initialize</c>.</summary>
        public Task OnServerInitializedAsync()
        {
            // Requests sent before 'initialize' finished are refused by the server, so the connection is shared only now.
            if (_rpc != null)
            {
                InstalloServer.AttachLsp(_rpc);
            }

            return Task.CompletedTask;
        }

        /// <summary>Called when <c>initialize</c> failed (for example a protocol major version mismatch).</summary>
        public Task<InitializationFailureContext?> OnServerInitializeFailedAsync(ILanguageClientInitializationInfo initializationState)
        {
            var message = initializationState.StatusMessage ?? initializationState.InitializationException?.Message ?? "unknown error";
            InstalloLog.Write("The language server failed to initialize: " + message);
            return Task.FromResult<InitializationFailureContext?>(new InitializationFailureContext { FailureMessage = "Installo: " + message });
        }

        /// <summary>Receives the JSON-RPC connection of the LSP client, for custom <c>installo/*</c> requests.</summary>
        public Task AttachForCustomMessageAsync(JsonRpc rpc)
        {
            _rpc = rpc;
            return Task.CompletedTask;
        }

        /// <summary>Stops and starts the server again (command "Restart language server").</summary>
        public async Task RestartAsync()
        {
            var stop = StopAsync;
            if (stop != null)
            {
                await stop.InvokeAsync(this, EventArgs.Empty).ConfigureAwait(false);
            }

            if (_rpc != null)
            {
                InstalloServer.DetachLsp(_rpc);
                _rpc = null;
            }

            await OnLoadedAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Copies the server's diagnostics to <see cref="InstalloServer"/> before Visual Studio puts them in the Error List.</summary>
    internal sealed class DiagnosticsMiddleLayer : ILanguageClientMiddleLayer
    {
        /// <summary>Only diagnostics are intercepted.</summary>
        public bool CanHandle(string methodName)
        {
            return methodName == "textDocument/publishDiagnostics";
        }

        /// <summary>Not used (notifications from the client are not changed).</summary>
        public Task HandleNotificationAsync(string methodName, JToken methodParam, Func<JToken, Task> sendNotification)
        {
            InstalloServer.RaiseNotification(methodName, methodParam);
            return sendNotification(methodParam);
        }

        /// <summary>Requests are passed through.</summary>
        public Task<JToken?> HandleRequestAsync(string methodName, JToken methodParam, Func<JToken, Task<JToken?>> sendRequest)
        {
            return sendRequest(methodParam);
        }
    }

    /// <summary>
    /// Gives an unsaved or untitled-yaml buffer of an installo file the installo content type, so the language client attaches
    /// (a <c>.yaml</c> file otherwise gets the generic YAML content type).
    /// </summary>
    [Export(typeof(Microsoft.VisualStudio.Text.Editor.IWpfTextViewCreationListener))]
    [ContentType("text")]
    [Microsoft.VisualStudio.Text.Editor.TextViewRole(Microsoft.VisualStudio.Text.Editor.PredefinedTextViewRoles.Document)]
    internal sealed class InstalloContentTypeAssigner : Microsoft.VisualStudio.Text.Editor.IWpfTextViewCreationListener
    {
        [Import]
        internal Microsoft.VisualStudio.Text.ITextDocumentFactoryService? DocumentFactory { get; set; }

        [Import]
        internal IContentTypeRegistryService? Registry { get; set; }

        /// <summary>Called for every document text view. Cheap: a file name check.</summary>
        public void TextViewCreated(Microsoft.VisualStudio.Text.Editor.IWpfTextView textView)
        {
            var buffer = textView.TextDataModel.DocumentBuffer;
            if (DocumentFactory == null || Registry == null || !DocumentFactory.TryGetTextDocument(buffer, out var doc) || !InstalloFiles.IsInstalloYaml(doc.FilePath))
            {
                return;
            }

            var type = Registry.GetContentType(InstalloContentType.Name);
            if (type != null && buffer.ContentType != type)
            {
                buffer.ChangeContentType(type, null);
            }
        }
    }
}


