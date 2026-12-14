using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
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

        public async Task<JToken?> RequestAsync(string method, JToken parameters)
        {
            string? text = null;
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            text = _buffer.Text; // used only when a private server process answers (the LSP client already knows the buffer)
            return await InstalloServer.RequestAsync(method, parameters, text).ConfigureAwait(false);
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

            VsShellUtilities.OpenDocument(ServiceProvider.GlobalProvider, fullPath);
            return true;
        }

        public async Task<IReadOnlyList<string>> PickAsync(string kind, bool multiple, string baseFolder)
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

            using (var dialog = new System.Windows.Forms.OpenFileDialog { InitialDirectory = start, Multiselect = multiple, CheckFileExists = true })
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
