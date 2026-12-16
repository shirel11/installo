using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Installo.Core.Detect;

/// <summary>An executable found in a folder, with the version resource fields.</summary>
/// <param name="Path">Path relative to the scanned folder, with forward slashes.</param>
/// <param name="ProductName">ProductName, or null.</param>
/// <param name="CompanyName">CompanyName, or null.</param>
/// <param name="FileDescription">FileDescription, or null.</param>
/// <param name="FileVersion">FileVersion, or null.</param>
/// <param name="HasIcon">True when the file has an icon group resource.</param>
public sealed record ScannedExecutable(string Path, string? ProductName, string? CompanyName, string? FileDescription, string? FileVersion, bool HasIcon);

/// <summary>Result of <see cref="PublishFolderScanner.Scan"/>.</summary>
/// <param name="Exists">False when the folder is missing.</param>
/// <param name="FileCount">Number of files seen (the walk stops at the cap).</param>
/// <param name="TotalBytes">Sum of their sizes.</param>
/// <param name="Executables">The .exe files, the most likely main application first.</param>
/// <param name="Icons">Relative paths of .ico files.</param>
public sealed record FolderScan(bool Exists, int FileCount, long TotalBytes, IReadOnlyList<ScannedExecutable> Executables, IReadOnlyList<string> Icons);

/// <summary>Looks inside a publish folder: how big it is and which executables and icons it holds.</summary>
public static partial class PublishFolderScanner
{
    /// <summary>The walk stops after this many files.</summary>
    public const int MaxFiles = 20000;

    [LibraryImport("shell32.dll", EntryPoint = "ExtractIconExW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint icons);

    /// <summary>Scans <paramref name="folder"/>. A missing folder gives <c>Exists = false</c>.</summary>
    public static FolderScan Scan(string folder)
    {
        var root = Path.GetFullPath(folder);
        if (!Directory.Exists(root))
        {
            return new FolderScan(false, 0, 0, [], []);
        }

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = 0 };
        var count = 0;
        long bytes = 0;
        var exes = new List<(string Rel, long Size)>();
        var icons = new List<string>();
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", options))
        {
            if (++count > MaxFiles)
            {
                count = MaxFiles;
                break;
            }

            bytes += file.Length;
            var rel = Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
            if (file.Extension.Equals(".exe", StringComparison.OrdinalIgnoreCase))
            {
                if (!file.Name.Equals("createdump.exe", StringComparison.OrdinalIgnoreCase))
                {
                    exes.Add((rel, file.Length));
                }
            }
            else if (file.Extension.Equals(".ico", StringComparison.OrdinalIgnoreCase))
            {
                icons.Add(rel);
            }
        }

        var projectName = ProjectNameOf(root);
        var ordered = exes
            .OrderBy(e => string.Equals(Path.GetFileNameWithoutExtension(e.Rel), projectName, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenByDescending(e => e.Size)
            .ThenBy(e => e.Rel, StringComparer.OrdinalIgnoreCase)
            .Select(e => Describe(root, e.Rel))
            .ToList();
        icons.Sort(StringComparer.OrdinalIgnoreCase);
        return new FolderScan(true, count, bytes, ordered, icons);
    }

    /// <summary>The project folder name when the folder is a <c>bin/.../publish</c> folder, else the folder's own name.</summary>
    private static string ProjectNameOf(string root)
    {
        var segments = root.Split('\\', '/');
        var bin = Array.FindLastIndex(segments, s => s.Equals("bin", StringComparison.OrdinalIgnoreCase));
        return bin > 0 ? segments[bin - 1] : segments[^1];
    }

    private static ScannedExecutable Describe(string root, string rel)
    {
        var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        string? product = null, company = null, description = null, version = null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(full);
            product = Clean(info.ProductName);
            company = Clean(info.CompanyName);
            description = Clean(info.FileDescription);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable version info is reported as absent.
        }

        // The real version: a managed apphost reports 0.0.0.0, so this also looks at the dll next to it.
        version = ExecutableVersionReader.Read(full)?.Version;
        return new ScannedExecutable(rel, product, company, description, version, HasIcon(full));
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static bool HasIcon(string file)
    {
        try
        {
            return ExtractIconEx(file, -1, null, null, 0) > 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
