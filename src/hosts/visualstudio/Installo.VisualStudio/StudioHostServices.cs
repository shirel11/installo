using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.TextManager.Interop;
using Newtonsoft.Json.Linq;

namespace Installo.VisualStudio
{
    /// <summary>The Visual Studio side of <see cref="IStudioHostServices"/>: language server, pickers, opening files, theme.</summary>
    internal sealed class StudioHostServices : IStudioHostServices
    {
        private readonly VsDocumentBuffer _buffer;
        private readonly Action<JObject> _post;
        private readonly VsThemeSource _theme = new VsThemeSource();

        public StudioHostServices(VsDocumentBuffer buffer, Action<JObject> post)
        {
            _buffer = buffer;
            _post = post;
        }

        public string Locale => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "he" ? "he" : "en";

        public void Post(JObject message)
        {
            _post(message);
        }

        public async Task<JToken?> RequestAsync(string method, JToken parameters, CancellationToken cancellationToken)
        {
            string? text = null;
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            text = _buffer.Text; // used only when a private server process answers (the LSP client already knows the buffer)
            return await InstalloServer.RequestAsync(method, parameters, text, cancellationToken).ConfigureAwait(false);
        }

        public void Log(string line)
        {
            InstalloLog.Write(line);
        }

        public ThemeMessage CurrentTheme()
        {
            return ThemeMapper.Build(_theme);
        }

        public JArray? KnownDiagnostics(string uri)
        {
            return InstalloServer.KnownDiagnostics(uri);
        }

        public async Task<bool> OpenPathAsync(string fullPath)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (Directory.Exists(fullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + fullPath + "\"") { UseShellExecute = false });
                return true;
            }

            if (!File.Exists(fullPath))
            {
                return false;
            }

            if (IsBinaryOutput(fullPath))
            {
                // An installer or program cannot be shown as text: open its folder with the file selected. Explorer needs
                // /select,"path" as ONE raw argument string; a path with a space must not be quoted as a whole.
                Process.Start(new ProcessStartInfo("explorer.exe", SelectArguments(fullPath)) { UseShellExecute = false });
                return true;
            }

            VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, fullPath);
            return true;
        }

        /// <summary>The Explorer command line that selects <paramref name="path"/> (quotes around the path only).</summary>
        internal static string SelectArguments(string path) => "/select,\"" + path + "\"";

        /// <summary>True for files that are not text: installers, programs, cabinets.</summary>
        internal static bool IsBinaryOutput(string path)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            return ext == ".msi" || ext == ".msp" || ext == ".mst" || ext == ".exe" || ext == ".cab" || ext == ".dll" || ext == ".msix" || ext == ".appx";
        }

        public async Task<IReadOnlyList<string>> PickAsync(string kind, bool multiple, string baseFolder, IReadOnlyList<string> accept)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var start = Directory.Exists(baseFolder) ? baseFolder : Environment.CurrentDirectory;
            if (kind == "folder")
            {
                using (var dialog = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = start, ShowNewFolderButton = true })
                {
                    return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? new[] { dialog.SelectedPath } : new string[0];
                }
            }

            using (var dialog = new System.Windows.Forms.OpenFileDialog { InitialDirectory = start, Multiselect = multiple, CheckFileExists = true, Filter = Protocol.DialogFilter(accept) })
            {
                return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.FileNames : new string[0];
            }
        }

        public void RevealText(int offset)
        {
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                var path = _buffer.FilePath;
                if (path.Length == 0)
                {
                    return;
                }

                // Open the same document in the standard text editor (a second view of the SAME buffer).
                VsShellUtilities.OpenDocumentWithSpecificEditor(ServiceProvider.GlobalProvider, path, VSConstants.GUID_TextEditorFactory, VSConstants.LOGVIEWID_TextView);
                var view = VsShellUtilities.IsDocumentOpen(ServiceProvider.GlobalProvider, path, VSConstants.LOGVIEWID_TextView, out _, out _, out var frame)
                    ? VsShellUtilities.GetTextView(frame)
                    : null;
                if (view == null)
                {
                    return;
                }

                var text = _buffer.Text;
                var o = Math.Max(0, Math.Min(offset, text.Length));
                var line = 0;
                var col = 0;
                for (var i = 0; i < o; i++)
                {
                    if (text[i] == '\n')
                    {
                        line++;
                        col = 0;
                    }
                    else if (text[i] != '\r')
                    {
                        col++;
                    }
                }

                view.SetCaretPos(line, col);
                view.CenterLines(line, 1);
                frame?.Show();
            });
        }
    }
}
