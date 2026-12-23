using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;

namespace Installo.VisualStudio
{
    /// <summary>Finds the installo.yaml a command should act on. All methods need the UI thread.</summary>
    internal static class ProjectLocator
    {
        /// <summary>The full path of the active document, or null.</summary>
        public static string? ActiveDocumentPath()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            try
            {
                var dte = Package.GetGlobalService(typeof(EnvDTE.DTE)) as EnvDTE.DTE;
                var doc = dte?.ActiveDocument;
                return doc?.FullName;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException || ex is InvalidOperationException)
            {
                return null;
            }
        }

        /// <summary>The path of the single item selected in Solution Explorer, or null.</summary>
        public static string? SelectedItemPath()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            if (!(Package.GetGlobalService(typeof(SVsShellMonitorSelection)) is IVsMonitorSelection monitor))
            {
                return null;
            }

            var hierPtr = IntPtr.Zero;
            var containerPtr = IntPtr.Zero;
            try
            {
                if (ErrorHandler.Failed(monitor.GetCurrentSelection(out hierPtr, out var itemId, out var multi, out containerPtr)) || hierPtr == IntPtr.Zero || itemId == VSConstants.VSITEMID_SELECTION)
                {
                    return null;
                }

                var hierarchy = (IVsHierarchy)System.Runtime.InteropServices.Marshal.GetObjectForIUnknown(hierPtr);
                return ErrorHandler.Succeeded(hierarchy.GetCanonicalName(itemId, out var name)) ? name : null;
            }
            finally
            {
                if (hierPtr != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.Release(hierPtr);
                }

                if (containerPtr != IntPtr.Zero)
                {
                    System.Runtime.InteropServices.Marshal.Release(containerPtr);
                }
            }
        }

        /// <summary>The solution folder, or null when no solution or folder is open.</summary>
        public static string? SolutionFolder()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return Package.GetGlobalService(typeof(SVsSolution)) is IVsSolution s
                && ErrorHandler.Succeeded(s.GetSolutionInfo(out var dir, out _, out _))
                && !string.IsNullOrEmpty(dir)
                    ? dir
                    : null;
        }

        /// <summary>
        /// The file a "start from the solution" command reads: the selected .csproj, .vbproj or .fsproj when a project node
        /// is selected, else the open solution file. Null when no solution is open.
        /// </summary>
        public static string? SolutionOrProjectFile()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var selected = SelectedItemPath();
            var ext = selected == null ? string.Empty : Path.GetExtension(selected).ToLowerInvariant();
            if ((ext == ".csproj" || ext == ".vbproj" || ext == ".fsproj") && File.Exists(selected))
            {
                return WithDiskCase(selected!);
            }

            return Package.GetGlobalService(typeof(SVsSolution)) is IVsSolution s
                && ErrorHandler.Succeeded(s.GetSolutionInfo(out _, out var file, out _))
                && !string.IsNullOrEmpty(file)
                && File.Exists(file)
                    ? WithDiskCase(file)
                    : null;
        }

        /// <summary>
        /// The path with the file name spelled as on disk. Visual Studio may hand out lower case paths, and the project
        /// name (and so the exe name and shortcut target) is read from the file name.
        /// </summary>
        private static string WithDiskCase(string path)
        {
            var dir = Path.GetDirectoryName(path);
            return dir == null ? path : Directory.GetFiles(dir, Path.GetFileName(path)).FirstOrDefault() ?? path;
        }

        /// <summary>
        /// The installo yaml a command acts on: the active document, else the selected item (or the folder it is in),
        /// else the only installo yaml found in the solution folder.
        /// </summary>
        public static string? Find()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            var active = ActiveDocumentPath();
            if (InstalloFiles.IsInstalloYaml(active))
            {
                return active;
            }

            var selected = SelectedItemPath();
            if (InstalloFiles.IsInstalloYaml(selected))
            {
                return selected;
            }

            var folder = SolutionFolder() ?? (selected != null && Directory.Exists(selected) ? selected : null);
            return folder == null ? null : FindInFolder(folder);
        }

        /// <summary>True when the active document or the selection is an installo yaml (for command visibility).</summary>
        public static bool IsInstalloContext()
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            return InstalloFiles.IsInstalloYaml(ActiveDocumentPath()) || InstalloFiles.IsInstalloYaml(SelectedItemPath());
        }

        /// <summary>The path of the installo yaml in a folder (searched three levels deep), preferring <c>installo.yaml</c> at the top.</summary>
        public static string? FindInFolder(string folder)
        {
            var candidates = new List<string>();
            Collect(folder, 0, candidates);
            return candidates
                .OrderBy(p => Path.GetFileName(p).Equals("installo.yaml", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(p => p.Count(c => c == Path.DirectorySeparatorChar))
                .ThenBy(p => p, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }

        private static void Collect(string folder, int depth, List<string> found)
        {
            try
            {
                found.AddRange(Directory.EnumerateFiles(folder, "*.yaml").Where(f => InstalloFiles.IsInstalloYaml(f)));
                if (depth >= 3)
                {
                    return;
                }

                foreach (var sub in Directory.EnumerateDirectories(folder))
                {
                    var name = Path.GetFileName(sub);
                    if (name.StartsWith(".", StringComparison.Ordinal) || name == "bin" || name == "obj" || name == "node_modules")
                    {
                        continue;
                    }

                    Collect(sub, depth + 1, found);
                }
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException || ex is IOException)
            {
                // Unreadable folder: skip it.
            }
        }
    }
}
