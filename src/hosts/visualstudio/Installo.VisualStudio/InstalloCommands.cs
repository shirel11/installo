using System;
using System.ComponentModel.Design;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Newtonsoft.Json.Linq;
using Task = System.Threading.Tasks.Task;

namespace Installo.VisualStudio
{
    /// <summary>The commands under Extensions &gt; Installo, the toolbar and the context menus.</summary>
    internal static class InstalloCommands
    {
        private static InstalloPackage _package = null!;

        /// <summary>Registers every command. Runs on the UI thread during package load.</summary>
        public static async Task InitializeAsync(InstalloPackage package)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            _package = package;
            var mcs = await package.GetServiceAsync(typeof(IMenuCommandService)) as OleMenuCommandService;
            if (mcs == null)
            {
                return;
            }

            Add(mcs, PackageIds.Build, BuildAsync, needsProject: true);
            Add(mcs, PackageIds.Validate, ValidateAsync);
            Add(mcs, PackageIds.Diff, DiffAsync);
            Add(mcs, PackageIds.Test, TestAsync, needsProject: true);
            Add(mcs, PackageIds.Preview, PreviewAsync, needsProject: true);
            Add(mcs, PackageIds.OpenStudio, OpenStudioAsync, needsProject: true);
            Add(mcs, PackageIds.NewItem, NewItemAsync);
            Add(mcs, PackageIds.ShowOutput, () => InstalloLog.ShowAsync());
            Add(mcs, PackageIds.RestartServer, RestartServerAsync);
            Add(mcs, PackageIds.BuildContext, BuildAsync, onlyInInstalloContext: true);
            Add(mcs, PackageIds.OpenStudioContext, OpenStudioAsync, onlyInInstalloContext: true);
            Add(mcs, PackageIds.CreateInstaller, () => StartFromSolutionAsync(openExisting: false));
            Add(mcs, PackageIds.OpenStudioFromSolution, () => StartFromSolutionAsync(openExisting: true));
        }

        private static void Add(OleMenuCommandService mcs, int id, Func<Task> run, bool needsProject = false, bool onlyInInstalloContext = false)
        {
            var command = new OleMenuCommand((s, e) => Run(run), new CommandID(PackageGuids.CommandSetGuid, id));
            command.BeforeQueryStatus += (s, e) =>
            {
                ThreadHelper.ThrowIfNotOnUIThread();
                var cmd = (OleMenuCommand)s;
                if (onlyInInstalloContext)
                {
                    cmd.Visible = ProjectLocator.IsInstalloContext();
                }

                // Cheap check only (this runs every time a menu opens): the real search happens when the command runs.
                cmd.Enabled = !needsProject || ProjectLocator.IsInstalloContext() || ProjectLocator.SolutionFolder() != null;
            };
            mcs.AddCommand(command);
        }

        private static void Run(Func<Task> action)
        {
            _ = ThreadHelper.JoinableTaskFactory.RunAsync(async () =>
            {
                try
                {
                    await action();
                }
                catch (RpcException ex)
                {
                    InstalloLog.Write("Error " + ex.Code + ": " + ex.Message);
                    await InstalloLog.ShowAsync();
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    InstalloLog.Write("Error: " + ex.Message);
                    await InstalloLog.ShowAsync();
                }
                finally
                {
                    await InstalloLog.ProgressAsync(string.Empty, 0, 0, done: true);
                }
            });
        }

        private static async Task<string?> RequireProjectAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var path = ProjectLocator.Find();
            if (path == null)
            {
                await InstalloLog.ShowMessageAsync("Open an installo.yaml file (or select it in Solution Explorer) first.");
            }

            return path;
        }

        private static JObject ProjectParams(string path)
        {
            return new JObject { ["uri"] = new Uri(path).AbsoluteUri };
        }

        /// <summary>Runs a long request, showing the server's progress in the status bar and the Output pane.</summary>
        private static async Task<JToken?> RunWithProgressAsync(string operation, string method, JObject parameters)
        {
            void OnNotification(string name, JToken? p)
            {
                if (name != "installo/progress" || p == null)
                {
                    return;
                }

                var step = (uint?)p["step"] ?? 0;
                var total = (uint?)p["total"] ?? 0;
                var message = (string?)p["message"] ?? operation;
                InstalloLog.Write("[" + step + "/" + total + "] " + message);
                _ = InstalloLog.ProgressAsync("Installo: " + message, step, total, done: false);
            }

            InstalloServer.Notification += OnNotification;
            try
            {
                await InstalloLog.ClearAsync();
                await InstalloLog.ShowAsync();
                await InstalloLog.ProgressAsync("Installo: " + operation + "...", 0, 1, done: false);
                return await InstalloServer.RequestAsync(method, parameters);
            }
            finally
            {
                InstalloServer.Notification -= OnNotification;
            }
        }

        /// <summary>Writes diagnostics as <c>file(line,col): severity CODE: message</c>, the format the Output window turns into links.</summary>
        private static int PrintDiagnostics(JToken? result)
        {
            var errors = 0;
            if (!(result?["diagnostics"] is JArray list))
            {
                return 0;
            }

            foreach (var d in list)
            {
                var severity = (string?)d["severity"] ?? "info";
                if (severity == "error")
                {
                    errors++;
                }

                var file = (string?)d["file"];
                var line = (int?)d["line"];
                var col = (int?)d["column"];
                var where = file == null ? string.Empty : file + (line != null ? "(" + line + "," + (col ?? 1) + ")" : string.Empty) + ": ";
                var href = (string?)d["href"];
                InstalloLog.Write(where + severity + " " + (string?)d["code"] + ": " + (string?)d["message"] + (href != null ? " (" + href + ")" : string.Empty));
            }

            return errors;
        }

        // ---- commands ----

        private static async Task BuildAsync()
        {
            var path = await RequireProjectAsync();
            if (path == null)
            {
                return;
            }

            await SaveDocumentAsync(path);
            var result = await RunWithProgressAsync("Build", "installo/build", ProjectParams(path));
            var errors = PrintDiagnostics(result);
            var ok = (bool?)result?["success"] == true;
            var msi = (string?)result?["msiPath"];
            if (ok && msi != null)
            {
                InstalloServer.LastMsiPath = msi;
                InstalloLog.Write("Build succeeded: " + msi);
                await InstalloLog.SetStatusAsync("Installo: build succeeded");
            }
            else
            {
                InstalloLog.Write("Build failed (" + errors + " error(s)).");
                await InstalloLog.SetStatusAsync("Installo: build failed");
            }
        }

        private static async Task ValidateAsync()
        {
            var msi = await PickMsiAsync("Select the MSI to validate", InstalloServer.LastMsiPath);
            if (msi == null)
            {
                return;
            }

            var result = await RunWithProgressAsync("Validate", "installo/validate", new JObject { ["msi"] = msi });
            var errors = PrintDiagnostics(result);
            InstalloLog.Write((bool?)result?["success"] == true ? "Validation passed: " + msi : "Validation found " + errors + " error(s): " + msi);
        }

        private static async Task DiffAsync()
        {
            var previous = await PickMsiAsync("Select the baseline (previous) MSI", null);
            if (previous == null)
            {
                return;
            }

            var current = InstalloServer.LastMsiPath;
            if (current == null || !File.Exists(current))
            {
                current = await PickMsiAsync("Select the new MSI", null);
                if (current == null)
                {
                    return;
                }
            }

            var result = await RunWithProgressAsync("Diff", "installo/diff", new JObject { ["previous"] = previous, ["current"] = current });
            PrintDiagnostics(result);
            var report = (string?)result?["report"];
            if (!string.IsNullOrEmpty(report))
            {
                InstalloLog.Write(string.Empty);
                foreach (var line in report!.Replace("\r\n", "\n").Split('\n'))
                {
                    InstalloLog.Write(line);
                }
            }
        }

        private static async Task TestAsync()
        {
            var path = await RequireProjectAsync();
            if (path == null)
            {
                return;
            }

            var go = await InstalloLog.AskAsync(
                "Test in Windows Sandbox\n\n" +
                "Installo will build nothing new: it takes the MSI of this project and runs install, repair and uninstall inside Windows Sandbox, a disposable, isolated virtual machine, then reports leftovers. " +
                "Your machine is not changed.\n\n" +
                "Windows Sandbox must be enabled (Windows features > Windows Sandbox; Pro, Enterprise or Education editions). " +
                "A Sandbox window opens and the run can take a few minutes.\n\nContinue?");
            if (!go)
            {
                return;
            }

            var result = await RunWithProgressAsync("Test in Sandbox", "installo/test", ProjectParams(path));
            PrintDiagnostics(result);
            if (result?["steps"] is JArray steps)
            {
                foreach (var s in steps)
                {
                    InstalloLog.Write("  " + (string?)s["name"] + ": " + ((bool?)s["succeeded"] == true ? "ok" : "FAILED") + " (exit code " + (string?)s["exitCode"] + ")");
                }
            }

            InstalloLog.Write((bool?)result?["success"] == true ? "Sandbox test passed." : "Sandbox test did not pass. " + (string?)result?["error"]);
            var logs = (string?)result?["logsFolder"];
            if (!string.IsNullOrEmpty(logs))
            {
                InstalloLog.Write("Logs: " + logs);
            }
        }

        private static async Task PreviewAsync()
        {
            var path = await RequireProjectAsync();
            if (path == null)
            {
                return;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var choice = PreviewDialog.Ask();
            if (choice == null)
            {
                return;
            }

            var p = ProjectParams(path);
            p["page"] = choice.Page;
            p["lang"] = choice.Language;
            p["dark"] = choice.Dark;
            var result = await RunWithProgressAsync("Preview", "installo/preview", p);
            var png = (string?)result?["png"];
            if (png == null)
            {
                InstalloLog.Write("The server returned no image.");
                return;
            }

            var folder = Path.Combine(Path.GetTempPath(), "Installo");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "preview-" + choice.Page + "-" + choice.Language + (choice.Dark ? "-dark" : string.Empty) + ".png");
            File.WriteAllBytes(file, Convert.FromBase64String(png));
            InstalloLog.Write("Preview written to " + file);
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            VsShellUtilities.OpenDocument(_package, file);
        }

        private static async Task OpenStudioAsync()
        {
            var path = await RequireProjectAsync();
            if (path == null)
            {
                return;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            OpenInStudio(path);
        }

        /// <summary>
        /// Right click on the solution or a project: finds the installo yaml next to it, or creates an empty <c>installo.yaml</c>
        /// (added to Solution Items), and opens it in Studio. A new or empty file opens the onboarding wizard on the solution or
        /// project, which fills in the product, files, shortcuts and screens from it.
        /// </summary>
        /// <param name="openExisting">True for "Open in Studio" (an existing project opens without asking).</param>
        private static async Task StartFromSolutionAsync(bool openExisting)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var source = ProjectLocator.SolutionOrProjectFile();
            if (source == null)
            {
                await InstalloLog.ShowMessageAsync("Open a solution first (and save it), then right click it in Solution Explorer.");
                return;
            }

            var folder = Path.GetDirectoryName(source)!;
            var yaml = ProjectLocator.FindInFolder(folder) ?? Path.Combine(folder, "installo.yaml");
            var exists = File.Exists(yaml);
            var empty = !exists || File.ReadAllText(yaml).Trim().Length == 0;
            if (!empty && !openExisting && !await InstalloLog.AskAsync("This solution already has an installer project:\n" + yaml + "\n\nOpen it in Installo Studio?"))
            {
                return;
            }

            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            if (!exists)
            {
                File.WriteAllText(yaml, string.Empty, new UTF8Encoding(false));
                InstalloLog.Write("Created " + yaml);
                if (source.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || source.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase))
                {
                    AddToSolutionItems(yaml);
                }
            }

            if (empty)
            {
                var relative = Uri.UnescapeDataString(new Uri(yaml).MakeRelativeUri(new Uri(source)).ToString());
                StudioSession.RequestStart(new Uri(yaml).AbsoluteUri, relative);
            }

            OpenInStudio(yaml);
        }

        /// <summary>
        /// Opens a file in Studio. The text editor opens it first, so the file is loaded into the document data
        /// that Studio then shares (one buffer, one undo history, one save).
        /// </summary>
        private static void OpenInStudio(string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            VsShellUtilities.OpenDocument(_package, path);
            VsShellUtilities.OpenDocumentWithSpecificEditor(_package, path, PackageGuids.EditorFactoryGuid, VSConstants.LOGVIEWID_Designer);
        }

        /// <summary>Adds a file to the "Solution Items" solution folder (created when missing). Failures are only logged.</summary>
        private static void AddToSolutionItems(string path)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var solution = (EnvDTE80.Solution2)((EnvDTE.DTE)Package.GetGlobalService(typeof(EnvDTE.DTE))).Solution;
                EnvDTE.Project? folder = null;
                foreach (EnvDTE.Project p in solution.Projects)
                {
                    if (p.Kind == EnvDTE80.ProjectKinds.vsProjectKindSolutionFolder && p.Name == "Solution Items")
                    {
                        folder = p;
                    }
                }

                (folder ?? solution.AddSolutionFolder("Solution Items")).ProjectItems.AddFromFile(path);
            }
            catch (Exception ex)
            {
                InstalloLog.Write("Could not add " + path + " to Solution Items: " + ex.Message);
            }
        }

        private static async Task NewItemAsync()
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            var selected = ProjectLocator.SelectedItemPath();
            var folder = selected != null && Directory.Exists(selected) ? selected
                : selected != null && File.Exists(selected) ? Path.GetDirectoryName(selected)
                : ProjectLocator.SolutionFolder();
            if (string.IsNullOrEmpty(folder))
            {
                await InstalloLog.ShowMessageAsync("Open a solution or folder first, or select a folder in Solution Explorer.");
                return;
            }

            var target = Path.Combine(folder!, "installo.yaml");
            for (var i = 2; File.Exists(target); i++)
            {
                target = Path.Combine(folder!, "installo" + i + ".installo.yaml");
            }

            File.WriteAllText(target, TemplateText(), new UTF8Encoding(false));
            InstalloLog.Write("Created " + target);
            VsShellUtilities.OpenDocument(_package, target);
        }

        private static string TemplateText()
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Installo.VisualStudio.Template.installo.yaml"))
            using (var r = new StreamReader(s!, Encoding.UTF8))
            {
                return r.ReadToEnd().Replace("$guid1$", Guid.NewGuid().ToString().ToUpperInvariant());
            }
        }

        private static async Task RestartServerAsync()
        {
            InstalloServer.StopPrivate();
            await InstalloLog.ShowAsync();
            InstalloLog.Write("Restart requested. The language server restarts the next time an installo.yaml is opened as text; commands start a fresh server process.");
            var model = (Microsoft.VisualStudio.ComponentModelHost.IComponentModel?)await _package.GetServiceAsync(typeof(Microsoft.VisualStudio.ComponentModelHost.SComponentModel));
            var client = model?.DefaultExportProvider.GetExportedValues<Microsoft.VisualStudio.LanguageServer.Client.ILanguageClient>().OfType<InstalloLanguageClient>().FirstOrDefault();
            if (client != null)
            {
                await client.RestartAsync();
            }
        }

        // ---- helpers ----

        private static async Task SaveDocumentAsync(string path)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            try
            {
                var dte = Package.GetGlobalService(typeof(EnvDTE.DTE)) as EnvDTE.DTE;
                foreach (EnvDTE.Document doc in dte?.Documents ?? throw new InvalidOperationException())
                {
                    if (!doc.Saved && string.Equals(doc.FullName, path, StringComparison.OrdinalIgnoreCase))
                    {
                        doc.Save();
                    }
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is System.Runtime.InteropServices.COMException)
            {
                // Saving is a convenience: the server already knows the unsaved text of an open document.
            }
        }

        private static async Task<string?> PickMsiAsync(string title, string? preselect)
        {
            await ThreadHelper.JoinableTaskFactory.SwitchToMainThreadAsync();
            using (var dialog = new System.Windows.Forms.OpenFileDialog
            {
                Title = title,
                Filter = "MSI packages (*.msi)|*.msi|All files (*.*)|*.*",
                CheckFileExists = true,
                FileName = preselect != null && File.Exists(preselect) ? preselect : string.Empty,
            })
            {
                return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.FileName : null;
            }
        }
    }
}

