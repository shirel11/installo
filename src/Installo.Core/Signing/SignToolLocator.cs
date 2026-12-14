namespace Installo.Core.Signing;

/// <summary>Finds signtool.exe from the Windows SDK.</summary>
public static class SignToolLocator
{
    /// <summary>Environment variable that overrides the search.</summary>
    public const string EnvironmentVariable = "INSTALLO_SIGNTOOL";

    /// <summary>Returns the signtool.exe path, or null when none is found.</summary>
    public static string? Find()
    {
        string? fromEnv = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return File.Exists(fromEnv) ? fromEnv : null;
        }

        string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (string.IsNullOrEmpty(pf86))
        {
            return null;
        }

        string bin = Path.Combine(pf86, "Windows Kits", "10", "bin");
        if (!Directory.Exists(bin))
        {
            return null;
        }

        IEnumerable<string> versioned = Directory.EnumerateDirectories(bin)
            .Select(d => (Dir: d, Ver: Version.TryParse(Path.GetFileName(d), out Version? v) ? v : null))
            .Where(x => x.Ver is not null)
            .OrderByDescending(x => x.Ver)
            .Select(x => Path.Combine(x.Dir, "x64", "signtool.exe"));

        foreach (string candidate in versioned.Append(Path.Combine(bin, "x64", "signtool.exe")))
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>Returns the signtool.exe path or throws a <see cref="FileNotFoundException"/> that explains how to fix it.</summary>
    public static string Require() =>
        Find() ?? throw new FileNotFoundException(
            $"signtool.exe was not found. Install the Windows SDK (Windows Kits 10) or set the {EnvironmentVariable} environment variable to its full path.");
}
