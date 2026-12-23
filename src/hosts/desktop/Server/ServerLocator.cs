namespace Installo.Studio.Server;

/// <summary>Where a server command was found.</summary>
internal enum ServerSource
{
    /// <summary>The <c>installo</c> bundled next to the app.</summary>
    Bundled,

    /// <summary>On the PATH.</summary>
    Path,

    /// <summary>The repository build output, run through <c>dotnet</c>.</summary>
    Repo,
}

/// <summary>How to start <c>installo serve</c>.</summary>
/// <param name="Command">Executable to start.</param>
/// <param name="PrefixArgs">Arguments before <c>serve --stdio</c>, for example the dll when running through dotnet.</param>
/// <param name="Source">Where it came from, for the log.</param>
internal sealed record ServerCommand(string Command, IReadOnlyList<string> PrefixArgs, ServerSource Source)
{
    /// <summary>All arguments, ending with <c>serve --stdio</c>.</summary>
    public IReadOnlyList<string> Arguments => [.. PrefixArgs, "serve", "--stdio"];
}

/// <summary>What the locator needs to know. Injected so it is testable without the disk.</summary>
/// <param name="AppFolder">Folder of the running app.</param>
/// <param name="PathVar">Value of the PATH variable.</param>
/// <param name="Exists">True when a file exists.</param>
/// <param name="SearchRoots">Folders to search upward from for the repository build output.</param>
internal sealed record LocatorEnv(string AppFolder, string PathVar, Func<string, bool> Exists, IReadOnlyList<string> SearchRoots);

/// <summary>Finds <c>installo</c>: bundled with the app, else on PATH, else the repository build run through dotnet (same order as the VS Code extension).</summary>
internal static class ServerLocator
{
    /// <summary>
    /// Set to <c>1</c> by developers of Installo to also run a repository build found above the current folder. Off by default: that folder can be
    /// a project the user only opened, and a file planted there must never be run.
    /// </summary>
    public const string DeveloperVariable = "INSTALLO_DEV_SERVER";

    /// <summary>Build output folders of the CLI inside the repository, preferred first.</summary>
    public static readonly string[] RepoDllRelatives =
    [
        Path.Combine("src", "Installo.Cli", "bin", "Debug", "net10.0-windows", "installo.dll"),
        Path.Combine("src", "Installo.Cli", "bin", "Release", "net10.0-windows", "installo.dll"),
    ];

    /// <summary>Resolves the server command, or null when nothing is found.</summary>
    public static ServerCommand? Resolve(LocatorEnv env)
    {
        foreach (string candidate in new[] { Path.Combine(env.AppFolder, "installo.exe"), Path.Combine(env.AppFolder, "cli", "installo.exe") })
        {
            if (env.Exists(candidate))
            {
                return new ServerCommand(candidate, [], ServerSource.Bundled);
            }
        }

        foreach (string dir in env.PathVar.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = Path.Combine(dir.Trim().Trim('"'), "installo.exe");
            if (env.Exists(candidate))
            {
                return new ServerCommand(candidate, [], ServerSource.Path);
            }
        }

        foreach (string root in env.SearchRoots)
        {
            string? dir = Path.GetFullPath(root);
            while (dir is not null)
            {
                foreach (string relative in RepoDllRelatives)
                {
                    string candidate = Path.Combine(dir, relative);
                    if (env.Exists(candidate))
                    {
                        return new ServerCommand("dotnet", [candidate], ServerSource.Repo);
                    }
                }

                dir = Path.GetDirectoryName(dir);
            }
        }

        return null;
    }

    /// <summary>Where a repository build may be looked for: above the running app itself, and above the current folder only for an opted in developer.</summary>
    public static IReadOnlyList<string> SearchRoots(string appFolder, string currentFolder, string? developer) =>
        developer == "1" ? [appFolder, currentFolder] : [appFolder];

    /// <summary>Resolves with the real environment.</summary>
    public static ServerCommand? ResolveDefault() =>
        Resolve(new LocatorEnv(
            StudioPaths.AppFolder,
            Environment.GetEnvironmentVariable("PATH") ?? string.Empty,
            File.Exists,
            SearchRoots(StudioPaths.AppFolder, Environment.CurrentDirectory, Environment.GetEnvironmentVariable(DeveloperVariable))));
}
