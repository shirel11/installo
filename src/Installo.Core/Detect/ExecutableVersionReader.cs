using System.Diagnostics;
using System.Reflection;

namespace Installo.Core.Detect;

/// <summary>Where a version read by <see cref="ExecutableVersionReader"/> came from.</summary>
public enum VersionSource
{
    /// <summary>The Win32 FileVersion of the file.</summary>
    FileVersion,

    /// <summary>The Win32 ProductVersion of the file.</summary>
    ProductVersion,

    /// <summary>The assembly version (the executable itself, or the dll next to a managed apphost).</summary>
    Assembly,
}

/// <summary>A version found in an executable.</summary>
/// <param name="Version">The version text (for example <c>1.2.3.0</c>).</param>
/// <param name="Source">Where it was read from.</param>
/// <param name="File">The file it was read from (the executable, or the dll next to it).</param>
public sealed record ExecutableVersion(string Version, VersionSource Source, string File);

/// <summary>
/// Reads the real version of a program: the Win32 version resource first, then the assembly version. A managed apphost
/// (<c>App.exe</c> next to <c>App.dll</c>) usually carries no version of its own, so the dll next to it is read as well.
/// A version of 0.0.0.0 counts as "no version".
/// </summary>
public static class ExecutableVersionReader
{
    /// <summary>Returns the version of <paramref name="exePath"/>, or null when neither the file nor its sibling dll has a real one.</summary>
    public static ExecutableVersion? Read(string exePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(exePath);
        var full = Path.GetFullPath(exePath);
        if (!File.Exists(full))
        {
            return null;
        }

        if (FromResource(full) is { } own)
        {
            return own;
        }

        if (FromAssembly(full) is { } asm)
        {
            return asm;
        }

        var sibling = Path.ChangeExtension(full, ".dll");
        if (!string.Equals(sibling, full, StringComparison.OrdinalIgnoreCase) && File.Exists(sibling))
        {
            return FromResource(sibling) ?? FromAssembly(sibling);
        }

        return null;
    }

    private static ExecutableVersion? FromResource(string file)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(file);
            // The numeric fields of the fixed version info: the same value Windows Installer reads, free of text such as "(WinBuild...)".
            if (Numeric(info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart) is { } fileVersion)
            {
                return new ExecutableVersion(fileVersion, VersionSource.FileVersion, file);
            }

            if (Numeric(info.ProductMajorPart, info.ProductMinorPart, info.ProductBuildPart, info.ProductPrivatePart) is { } productVersion)
            {
                return new ExecutableVersion(productVersion, VersionSource.ProductVersion, file);
            }

            // Some files only have the text (a string version resource without fixed info).
            if (Usable(info.FileVersion) is { } fileText)
            {
                return new ExecutableVersion(fileText, VersionSource.FileVersion, file);
            }

            if (Usable(info.ProductVersion) is { } productText)
            {
                return new ExecutableVersion(productText, VersionSource.ProductVersion, file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Unreadable version info counts as absent.
        }

        return null;
    }

    private static ExecutableVersion? FromAssembly(string file)
    {
        try
        {
            var version = AssemblyName.GetAssemblyName(file).Version;
            if (version is not null && version != new Version(0, 0, 0, 0))
            {
                return new ExecutableVersion(version.ToString(), VersionSource.Assembly, file);
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or IOException or UnauthorizedAccessException or FileLoadException)
        {
            // Not a managed file.
        }

        return null;
    }

    private static string? Numeric(int major, int minor, int build, int revision) =>
        (major | minor | build | revision) == 0 ? null : $"{major}.{minor}.{build}.{revision}";

    /// <summary>The version text without build metadata, or null when it is empty or only zeros.</summary>
    private static string? Usable(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var cleaned = text.Trim();
        var plus = cleaned.IndexOf('+', StringComparison.Ordinal);
        if (plus > 0)
        {
            cleaned = cleaned[..plus];
        }

        // Only zeros in the numeric fields (0, 0.0, 0.0.0.0) means the file has no real version.
        foreach (var part in cleaned.Split('.', '-'))
        {
            if (!long.TryParse(part, out var n) || n != 0)
            {
                return cleaned;
            }
        }

        return null;
    }
}
