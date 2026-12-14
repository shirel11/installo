namespace Installo.Core.Build;

/// <summary>Finds the folder with the built updater (<c>Installo.Updater.exe</c> and the files it needs) that the build adds to products with <c>updates:</c>.</summary>
public static class UpdaterLocator
{
    /// <summary>File name of the updater.</summary>
    public const string ExeName = "Installo.Updater.exe";

    /// <summary>Environment variable that names the folder with the updater files.</summary>
    public const string DirectoryVariable = "INSTALLO_UPDATER_DIR";

    /// <summary>
    /// Search order: <paramref name="overrideDirectory"/>, <c>%INSTALLO_UPDATER_DIR%</c>, <c>&lt;app base&gt;\updater</c>, then the newest
    /// <c>src\Installo.Updater\bin\&lt;configuration&gt;\&lt;framework&gt;</c> in any parent folder of the app base (the development layout).
    /// </summary>
    /// <param name="overrideDirectory">Folder given by the caller, or null.</param>
    /// <returns>The folder, or null when the updater was not built.</returns>
    public static DirectoryInfo? Find(string? overrideDirectory = null)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            candidates.Add(overrideDirectory);
        }

        var fromEnvironment = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            candidates.Add(fromEnvironment);
        }

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "updater"));
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var bin = Path.Combine(dir.FullName, "src", "Installo.Updater", "bin");
            if (Directory.Exists(bin))
            {
                candidates.AddRange(Directory.EnumerateFiles(bin, ExeName, SearchOption.AllDirectories)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .Select(f => Path.GetDirectoryName(f)!));
            }
        }

        var found = candidates.FirstOrDefault(c => File.Exists(Path.Combine(c, ExeName)));
        return found is null ? null : new DirectoryInfo(found);
    }
}
