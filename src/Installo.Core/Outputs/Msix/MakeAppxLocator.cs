namespace Installo.Core.Outputs.Msix;

/// <summary>Finds makeappx.exe from the Windows SDK, the same way <see cref="Signing.SignToolLocator"/> finds signtool.exe.</summary>
public static class MakeAppxLocator
{
    /// <summary>Environment variable that overrides the search.</summary>
    public const string EnvironmentVariable = "INSTALLO_MAKEAPPX";

    /// <summary>Returns the makeappx.exe path, or null when none is found.</summary>
    public static string? Find()
    {
        var fromEnv = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
            return File.Exists(fromEnv) ? fromEnv : null;

        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (string.IsNullOrEmpty(pf86))
            return null;

        var bin = Path.Combine(pf86, "Windows Kits", "10", "bin");
        if (!Directory.Exists(bin))
            return null;

        var versioned = Directory.EnumerateDirectories(bin)
            .Select(d => (Dir: d, Ver: Version.TryParse(Path.GetFileName(d), out var v) ? v : null))
            .Where(x => x.Ver is not null)
            .OrderByDescending(x => x.Ver)
            .Select(x => Path.Combine(x.Dir, "x64", "makeappx.exe"));

        foreach (var candidate in versioned.Append(Path.Combine(bin, "x64", "makeappx.exe")))
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
