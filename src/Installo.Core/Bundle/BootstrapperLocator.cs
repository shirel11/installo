namespace Installo.Core.Bundle;

/// <summary>Finds the built native bootstrapper (<c>InstalloSetup.exe</c>) for a package platform.</summary>
public static class BootstrapperLocator
{
    /// <summary>Environment variable that overrides the folder searched first (x86, x64 and arm64 subfolders).</summary>
    public const string DirectoryVariable = "INSTALLO_BOOTSTRAPPER_DIR";

    /// <summary>File name of the stub.</summary>
    public const string FileName = "InstalloSetup.exe";

    /// <summary>
    /// Search order: <c>%INSTALLO_BOOTSTRAPPER_DIR%\&lt;platform&gt;</c>, <c>&lt;app base&gt;\native\&lt;platform&gt;</c>, then
    /// <c>src\Native\Bootstrapper\bin\&lt;platform&gt;\Release</c> in any parent folder of the app base.
    /// </summary>
    /// <param name="platform"><c>x86</c>, <c>x64</c> or <c>arm64</c> (case-insensitive).</param>
    /// <returns>The file, or null when it has not been built.</returns>
    public static FileInfo? Find(string platform)
    {
        var folder = platform.ToLowerInvariant() switch
        {
            "x86" or "win32" => "x86",
            "x64" or "amd64" => "x64",
            "arm64" => "arm64",
            _ => throw new ArgumentException($"Unknown platform '{platform}' (use x86, x64 or arm64).", nameof(platform)),
        };

        var candidates = new List<string>();
        var overrideDir = Environment.GetEnvironmentVariable(DirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            candidates.Add(Path.Combine(overrideDir, folder, FileName));
        }

        candidates.Add(Path.Combine(AppContext.BaseDirectory, "native", folder, FileName));
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            candidates.Add(Path.Combine(dir.FullName, "src", "Native", "Bootstrapper", "bin", folder, "Release", FileName));
        }

        var found = candidates.FirstOrDefault(File.Exists);
        return found is null ? null : new FileInfo(found);
    }
}
