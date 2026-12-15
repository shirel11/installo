namespace Installo.Core.Build.EmbeddedUi;

/// <summary>Finds the built Embedded UI handler DLL (<c>InstalloEmbeddedUi.dll</c>) for a package platform.</summary>
public static class EmbeddedUiLocator
{
    /// <summary>Environment variable that overrides the folder searched first (it holds x86, x64 and arm64 subfolders).</summary>
    public const string DllDirectoryVariable = "INSTALLO_EMBEDDED_UI_DIR";

    /// <summary>
    /// Search order: <c>%INSTALLO_EMBEDDED_UI_DIR%\&lt;platform&gt;</c>, <c>&lt;app base&gt;\native\&lt;platform&gt;</c>, then
    /// <c>src\Native\EmbeddedUi\bin\&lt;platform&gt;\Release</c> in any parent folder of the app base (the <c>build-native.ps1</c> layout).
    /// </summary>
    /// <param name="platform">Package platform: <c>x86</c>, <c>x64</c> or <c>arm64</c> (case-insensitive).</param>
    /// <param name="preview">Find the developer preview copy (<c>Preview</c> folders) instead of the shipping DLL.</param>
    /// <returns>The DLL, or <see langword="null"/> when it has not been built.</returns>
    public static FileInfo? FindDll(string platform, bool preview = false)
    {
        var folder = platform.ToLowerInvariant() switch
        {
            "x86" or "win32" => "x86",
            "x64" or "amd64" => "x64",
            "arm64" => "arm64",
            _ => throw new ArgumentException($"Unknown platform '{platform}' (use x86, x64 or arm64).", nameof(platform)),
        };

        var candidates = new List<string>();
        var overrideDir = Environment.GetEnvironmentVariable(DllDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(overrideDir))
        {
            candidates.Add(preview ? Path.Combine(overrideDir, folder, "Preview", EmbeddedUiRows.DllFileName) : Path.Combine(overrideDir, folder, EmbeddedUiRows.DllFileName));
        }

        candidates.Add(preview ? Path.Combine(AppContext.BaseDirectory, "native", folder, "Preview", EmbeddedUiRows.DllFileName) : Path.Combine(AppContext.BaseDirectory, "native", folder, EmbeddedUiRows.DllFileName));
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            candidates.Add(Path.Combine(dir.FullName, "src", "Native", "EmbeddedUi", "bin", folder, preview ? "Preview" : "Release", EmbeddedUiRows.DllFileName));
        }

        var found = candidates.FirstOrDefault(File.Exists);
        return found is null ? null : new FileInfo(found);
    }
}
