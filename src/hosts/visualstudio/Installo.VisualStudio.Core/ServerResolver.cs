using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Installo.VisualStudio.Core
{
    /// <summary>Where a resolved server command came from (shown in the Output pane).</summary>
    public enum ServerSource
    {
        /// <summary>The <c>Installo &gt; Server path</c> option.</summary>
        Setting,

        /// <summary><c>installo.exe</c> found on PATH.</summary>
        Path,

        /// <summary>The repository Debug build of the CLI, run through <c>dotnet</c>.</summary>
        Repo,

        /// <summary>A known install folder: the global dotnet tool, or the CLI bundled with Installo Studio.</summary>
        Installed,
    }

    /// <summary>How to start <c>installo serve --stdio</c>.</summary>
    public sealed class ServerCommand
    {
        /// <summary>Creates a command.</summary>
        public ServerCommand(string command, IReadOnlyList<string> prefixArgs, ServerSource source)
        {
            Command = command;
            PrefixArgs = prefixArgs;
            Source = source;
        }

        /// <summary>Executable to start.</summary>
        public string Command { get; }

        /// <summary>Arguments placed before <c>serve --stdio</c>, for example the dll path when running through dotnet.</summary>
        public IReadOnlyList<string> PrefixArgs { get; }

        /// <summary>Where the command was found.</summary>
        public ServerSource Source { get; }

        /// <summary>The full argument list for the language server.</summary>
        public IReadOnlyList<string> ServeArguments()
        {
            return PrefixArgs.Concat(new[] { "serve", "--stdio" }).ToList();
        }

        /// <summary>The argument list for any CLI verb (build, validate, ...), for the same executable.</summary>
        public IReadOnlyList<string> Arguments(params string[] verbArgs)
        {
            return PrefixArgs.Concat(verbArgs).ToList();
        }
    }

    /// <summary>
    /// Finds the server: the setting, then <c>installo.exe</c> on PATH, then the known install folders
    /// (<see cref="KnownInstallPaths"/>), then, only for an opted in developer, the repository Debug build run through <c>dotnet</c>.
    /// Everything touching the disk is injected.
    /// </summary>
    public sealed class ServerResolver
    {
        /// <summary>Relative path of the Debug build output of the CLI inside the repository.</summary>
        public static readonly string RepoDllRelative = Path.Combine("src", "Installo.Cli", "bin", "Debug", "net10.0-windows", "installo.dll");

        /// <summary>The command that installs the CLI as a global dotnet tool (shown when no server is found).</summary>
        public const string InstallCommand = "dotnet tool install -g Installo.Cli";

        /// <summary>
        /// The environment variable that lets developers of Installo run a repository build found above the open solution (set it to <c>1</c>).
        /// Off by default: any repository can plant such a dll, and opening a solution must not run code from it.
        /// </summary>
        public const string DeveloperVariable = "INSTALLO_DEV_SERVER";

        private readonly Func<string, bool> _exists;

        /// <summary>Creates a resolver. <paramref name="exists"/> tells whether a file exists.</summary>
        public ServerResolver(Func<string, bool> exists)
        {
            _exists = exists;
        }

        /// <summary>Creates a resolver that checks the real disk.</summary>
        public static ServerResolver ForDisk()
        {
            return new ServerResolver(File.Exists);
        }

        /// <summary>
        /// Resolves the server. A setting that points to a missing file returns null (no silent fallback).
        /// Returns null when nothing is found.
        /// </summary>
        /// <param name="setting">The Server path option (may be empty).</param>
        /// <param name="pathVar">Value of the PATH environment variable.</param>
        /// <param name="searchRoots">Folders to search upward from for the repository build (solution folder, open document folder).</param>
        /// <param name="knownInstalls">Full paths of <c>installo.exe</c> in known install folders, tried after PATH.</param>
        public ServerCommand? Resolve(string? setting, string? pathVar, IEnumerable<string> searchRoots, IEnumerable<string>? knownInstalls = null)
        {
            var configured = (setting ?? string.Empty).Trim().Trim('"');
            if (configured.Length > 0)
            {
                return _exists(configured) ? CommandFor(configured, ServerSource.Setting) : null;
            }

            var onPath = FindOnPath(pathVar);
            if (onPath != null)
            {
                return CommandFor(onPath, ServerSource.Path);
            }

            var installed = (knownInstalls ?? Enumerable.Empty<string>()).FirstOrDefault(p => !string.IsNullOrEmpty(p) && _exists(p));
            if (installed != null)
            {
                return CommandFor(installed, ServerSource.Installed);
            }

            var dll = FindRepoDll(searchRoots);
            return dll != null ? CommandFor(dll, ServerSource.Repo) : null;
        }

        /// <summary>The search roots for a repository build: <paramref name="roots"/> when <paramref name="developer"/> (the value of <see cref="DeveloperVariable"/>) is <c>1</c>, else none.</summary>
        public static IEnumerable<string> RepoSearchRoots(IEnumerable<string> roots, string? developer)
        {
            return developer == "1" ? roots : Enumerable.Empty<string>();
        }

        /// <summary>
        /// Where <c>installo.exe</c> lands without being on the PATH Visual Studio sees: the global dotnet tool folder
        /// (PATH changes reach Visual Studio only after a restart) and the CLI bundled with Installo Studio.
        /// </summary>
        /// <param name="userProfile">The user profile folder, or null.</param>
        /// <param name="programFiles">The 64-bit Program Files folder, or null.</param>
        public static IReadOnlyList<string> KnownInstallPaths(string? userProfile, string? programFiles)
        {
            var paths = new List<string>();
            if (!string.IsNullOrEmpty(userProfile))
            {
                paths.Add(Path.Combine(userProfile, ".dotnet", "tools", "installo.exe"));
            }

            // ponytail: default Studio install folder only; read INSTALLDIR from the registry if users move it.
            if (!string.IsNullOrEmpty(programFiles))
            {
                paths.Add(Path.Combine(programFiles, "Installo", "Installo Studio", "cli", "installo.exe"));
            }

            return paths;
        }

        /// <summary>Looks for <c>installo.exe</c> in the PATH folders.</summary>
        public string? FindOnPath(string? pathVar)
        {
            foreach (var raw in (pathVar ?? string.Empty).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var dir = raw.Trim().Trim('"');
                if (dir.Length == 0)
                {
                    continue;
                }

                var candidate = SafeCombine(dir, "installo.exe");
                if (candidate != null && _exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

        /// <summary>Walks up from each root looking for the repository build output of the CLI.</summary>
        public string? FindRepoDll(IEnumerable<string> roots)
        {
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                string? dir;
                try
                {
                    dir = Path.GetFullPath(root);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                while (dir != null)
                {
                    var candidate = SafeCombine(dir, RepoDllRelative);
                    if (candidate != null && _exists(candidate))
                    {
                        return candidate;
                    }

                    dir = Path.GetDirectoryName(dir);
                }
            }

            return null;
        }

        private static ServerCommand CommandFor(string file, ServerSource source)
        {
            return file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? new ServerCommand("dotnet", new[] { file }, source)
                : new ServerCommand(file, Array.Empty<string>(), source);
        }

        private static string? SafeCombine(string a, string b)
        {
            try
            {
                return Path.Combine(a, b);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }
    }
}
