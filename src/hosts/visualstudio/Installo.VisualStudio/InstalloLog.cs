using System;
using System.Threading.Tasks;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Installo.VisualStudio
{
    /// <summary>The "Installo" Output window pane and the status bar. Safe to call from any thread.</summary>
    internal static class InstalloLog
    {
        private static IVsOutputWindowPane? _pane;

        /// <summary>Appends a line to the Installo pane.</summary>
        public static void Write(string line)
        {
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
                GetPane()?.OutputStringThreadSafe(line + Environment.NewLine);
            });
        }

        /// <summary>Brings the Installo pane to the front.</summary>
        public static async Task ShowAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var pane = GetPane();
            pane?.Activate();
            if (Package.GetGlobalService(typeof(SVsUIShell)) is IVsUIShell shell)
            {
                var window = new Guid(ToolWindowGuids80.Outputwindow);
                if (ErrorHandler.Succeeded(shell.FindToolWindow((uint)__VSFINDTOOLWIN.FTW_fForceCreate, ref window, out var frame)))
                {
                    frame?.Show();
                }
            }
        }

        /// <summary>Clears the pane.</summary>
        public static async Task ClearAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            GetPane()?.Clear();
        }

        /// <summary>Shows a message box with an OK button.</summary>
        public static async Task ShowMessageAsync(string message)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            VsShellUtilities.ShowMessageBox(ServiceProvider.GlobalProvider, message, "Installo", OLEMSGICON.OLEMSGICON_INFO, OLEMSGBUTTON.OLEMSGBUTTON_OK, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_FIRST);
        }

        /// <summary>Yes/No question. Returns true for Yes.</summary>
        public static async Task<bool> AskAsync(string message)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var r = VsShellUtilities.ShowMessageBox(ServiceProvider.GlobalProvider, message, "Installo", OLEMSGICON.OLEMSGICON_QUERY, OLEMSGBUTTON.OLEMSGBUTTON_YESNO, OLEMSGDEFBUTTON.OLEMSGDEFBUTTON_SECOND);
            return r == 6; // IDYES
        }

        /// <summary>Sets the status bar text.</summary>
        public static async Task SetStatusAsync(string text)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (Package.GetGlobalService(typeof(SVsStatusbar)) is IVsStatusbar bar)
            {
                bar.SetText(text);
            }
        }

        /// <summary>Shows progress in the status bar. Call with <paramref name="done"/> true to clear it.</summary>
        public static async Task ProgressAsync(string label, uint step, uint total, bool done)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (Package.GetGlobalService(typeof(SVsStatusbar)) is IVsStatusbar bar)
            {
                uint cookie = 0;
                bar.Progress(ref cookie, done ? 0 : 1, label, done ? 0 : step, total);
                if (done)
                {
                    bar.FreezeOutput(0);
                    bar.Clear();
                }
            }
        }

        private static IVsOutputWindowPane? GetPane()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (_pane != null)
            {
                return _pane;
            }

            if (!(Package.GetGlobalService(typeof(SVsOutputWindow)) is IVsOutputWindow window))
            {
                return null;
            }

            var guid = PackageGuids.OutputPaneGuid;
            if (ErrorHandler.Failed(window.GetPane(ref guid, out var pane)) || pane == null)
            {
                window.CreatePane(ref guid, "Installo", 1, 1);
                window.GetPane(ref guid, out pane);
            }

            _pane = pane;
            return _pane;
        }
    }
}

