using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio.PlatformUI;
using Microsoft.VisualStudio.Shell;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Installo.VisualStudio
{
    /// <summary>
    /// The content of the visual editor: a WebView2 that shows studio-web and speaks the host contract
    /// (docs/studio-host-protocol.md) through a <see cref="StudioSession"/> bound to the shared text buffer.
    /// </summary>
    internal sealed class StudioControl : Grid, IDisposable
    {
        private readonly VsDocumentBuffer _buffer;
        private readonly StudioSession _session;
        private readonly StudioHostServices _services;
        private WebView2? _web;
        private bool _started;
        private bool _disposed;
        private bool _webReady;
        private bool _saving;
        private DateTime _lastFailure;

        public StudioControl(VsDocumentBuffer buffer)
        {
            _buffer = buffer;
            _services = new StudioHostServices(buffer, PostToWeb);
            _session = new StudioSession(buffer, _services);
            Loaded += (s, e) => Start();
            // Only when the control itself gets focus: the event bubbles up from the WebView too, and focusing it again from there recurses.
            GotKeyboardFocus += (s, e) =>
            {
                if (ReferenceEquals(e.NewFocus, this))
                {
                    _web?.Focus();
                }
            };
            VSColorTheme.ThemeChanged += OnThemeChanged;
            InstalloServer.Notification += OnServerNotification;
        }

        /// <summary>The window handle of the WebView2 host, used to route keys (zero before it exists).</summary>
        public IntPtr WebViewHandle => _web?.Handle ?? IntPtr.Zero;

        private static string UserDataFolder
        {
            get
            {
                // A fixed folder of our own: the classic "UserDataFolder conflict" happens when VS or another extension
                // already created a WebView2 environment with different options for the default folder.
                var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(local, "Installo", "VS", "WebView2");
            }
        }

        private static string StudioFolder
        {
            get
            {
                var asm = Path.GetDirectoryName(typeof(StudioControl).Assembly.Location) ?? string.Empty;
                return Path.Combine(asm, "Studio");
            }
        }

        private void Start()
        {
            if (_started || _disposed)
            {
                return;
            }

            _started = true;
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(InitializeAsync);
        }

        private async Task InitializeAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            try
            {
                Directory.CreateDirectory(UserDataFolder);
                var web = new WebView2
                {
                    CreationProperties = new CoreWebView2CreationProperties { UserDataFolder = UserDataFolder },
                    DefaultBackgroundColor = System.Drawing.Color.FromArgb(0xff, 0x1f, 0x1f, 0x1f),
                };
                _web = web;
                Children.Add(web);
                await web.EnsureCoreWebView2Async();
                if (_disposed)
                {
                    return;
                }

                var core = web.CoreWebView2;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsPasswordAutosaveEnabled = false;
                core.Settings.IsGeneralAutofillEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
#if DEBUG
                core.Settings.AreDevToolsEnabled = true;
#else
                core.Settings.AreDevToolsEnabled = false;
#endif
                await core.AddScriptToExecuteOnDocumentCreatedAsync(KeyRouting.UndoRedoScript);
                core.WebMessageReceived += OnWebMessage;
                core.NavigationStarting += OnNavigationStarting;
                core.NewWindowRequested += OnNewWindow;
                core.ProcessFailed += OnProcessFailed;
                core.WebResourceRequested += OnWebResourceRequested;

                var index = Path.Combine(StudioFolder, "index.html");
                if (File.Exists(index))
                {
                    core.SetVirtualHostNameToFolderMapping(Protocol.VirtualHost, StudioFolder, CoreWebView2HostResourceAccessKind.DenyCors);
                    core.AddWebResourceRequestedFilter(Protocol.Origin + "/index.html", CoreWebView2WebResourceContext.Document);
                    core.Navigate(Protocol.Origin + "/index.html");
                }
                else
                {
                    core.NavigateToString(StudioHtml.Build(new StudioHtmlOptions { IndexHtml = null, Nonce = StudioHtml.MakeNonce(), Theme = _services.CurrentTheme() }));
                }

                web.Focus();
            }
            catch (WebView2RuntimeNotFoundException)
            {
                ShowMessage("The WebView2 Runtime is not installed. Install it from https://developer.microsoft.com/microsoft-edge/webview2/ and reopen this editor. Use Open With > Source Code (Text) Editor meanwhile.");
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                InstalloLog.Write("Studio: the visual editor failed to start: " + ex);
                ShowMessage("The Installo Studio failed to start: " + ex.Message);
            }
        }

        /// <summary>A crashed page is loaded again; it asks for <c>init</c> and shows the document, which lives in Visual Studio.</summary>
        private void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            InstalloLog.Write("Studio: the WebView2 process failed: " + e.ProcessFailedKind);
            var browserGone = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited;
            if (!browserGone && e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited && e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
            {
                return; // helper processes restart on their own
            }

            _webReady = false;
            var again = DateTime.UtcNow - _lastFailure < TimeSpan.FromSeconds(10);
            _lastFailure = DateTime.UtcNow;

            // Not inside the event: the control must not be reloaded or disposed while it raises it.
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                await Task.Yield();
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                if (_disposed)
                {
                    return;
                }

                if (again)
                {
                    ReleaseWeb();
                    ShowMessage("The Installo Studio view keeps failing. Close this editor and open it again, or use Open With > Source Code (Text) Editor. Your document is safe.");
                }
                else if (browserGone)
                {
                    // The whole browser is gone, and this control with it: start a new one.
                    ReleaseWeb();
                    await InitializeAsync();
                }
                else
                {
                    _web?.CoreWebView2?.Reload();
                }
            });
        }

        private void ReleaseWeb()
        {
            Children.Clear();
            _web?.Dispose();
            _web = null;
        }

        /// <summary>
        /// Runs a save command of Visual Studio after the page wrote what the user typed in the last moment. Returns false when the command must
        /// simply run now: the page is not there, or this is the command that runs after the wait.
        /// </summary>
        public bool SaveAfterFlush(string dteCommand)
        {
            if (_saving || !_webReady || _disposed)
            {
                return false;
            }

            _saving = true;
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    await _session.FlushAsync(TimeSpan.FromSeconds(1));
                    await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                    ExecuteDte(dteCommand);
                }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    InstalloLog.Write("Studio: " + dteCommand + " failed: " + ex.Message);
                }
                finally
                {
                    _saving = false;
                }
            });
            return true;
        }

        private static void ExecuteDte(string command)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            (Package.GetGlobalService(typeof(EnvDTE.DTE)) as EnvDTE.DTE)?.ExecuteCommand(command);
        }

        private void ShowMessage(string text)
        {
            Children.Clear();
            Children.Add(new TextBlock
            {
                Text = text,
                Margin = new Thickness(16),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        private void OnWebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            var core = _web?.CoreWebView2;
            if (core == null)
            {
                return;
            }

            try
            {
                var index = File.ReadAllText(Path.Combine(StudioFolder, "index.html"), Encoding.UTF8);
                var html = StudioHtml.Build(new StudioHtmlOptions
                {
                    IndexHtml = index,
                    Nonce = StudioHtml.MakeNonce(), // a fresh nonce for every load
                    Theme = _services.CurrentTheme(),
                });
                var stream = new MemoryStream(Encoding.UTF8.GetBytes(html));
                e.Response = core.Environment.CreateWebResourceResponse(stream, 200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
            }
            catch (IOException ex)
            {
                InstalloLog.Write("Studio: cannot read index.html: " + ex.Message);
            }
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            _webReady = false; // the page (re)loads: wait for its "ready" message again
            if (!Protocol.IsTrustedSource(e.Uri) && !e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            {
                e.Cancel = true;
                OpenExternal(e.Uri);
            }
        }

        private void OnNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            OpenExternal(e.Uri);
        }

        private static void OpenExternal(string uri)
        {
            if (Uri.TryCreate(uri, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
            {
                Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
            }
        }

        private void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!Protocol.IsTrustedSource(e.Source))
            {
                InstalloLog.Write("Studio: ignored a message from an untrusted source: " + e.Source);
                return;
            }

            string json;
            try
            {
                json = e.WebMessageAsJson;
            }
            catch (ArgumentException)
            {
                return;
            }

            var hostKey = KeyRouting.ParseHostKey(json);
            if (hostKey != null)
            {
                HandleHostKey(hostKey);
                return;
            }

            if (Protocol.Parse(json)?.Type == WebMessageType.Ready)
            {
                _webReady = true;
            }

            _ = ThreadHelper.JoinableTaskFactory.RunAsync(() => _session.HandleAsync(json));
        }

        private void HandleHostKey(string key)
        {
            switch (key)
            {
                case "undo":
                    _buffer.Undo();
                    break;
                case "redo":
                    _buffer.Redo();
                    break;
                case "save":
                    if (!SaveAfterFlush("File.SaveSelectedItems") && !_saving)
                    {
                        ExecuteDte("File.SaveSelectedItems");
                    }

                    break;
            }
        }

        private void PostToWeb(JObject message)
        {
            var json = message.ToString(Formatting.None);
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                var core = _web?.CoreWebView2;
                if (_disposed || !_webReady || core == null)
                {
                    return;
                }

                core.PostWebMessageAsJson(json);
            });
        }

        private void OnThemeChanged(ThemeChangedEventArgs e)
        {
            _session.OnThemeChanged();
        }

        private void OnServerNotification(string method, JToken? parameters)
        {
            _session.OnServerNotification(method, parameters);
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            VSColorTheme.ThemeChanged -= OnThemeChanged;
            InstalloServer.Notification -= OnServerNotification;
            _session.Dispose();
            _buffer.Dispose();
            _web?.Dispose();
            _web = null;
        }
    }
}

