namespace Installo.Core.Detect;

/// <summary>
/// The one rule for "which executable is the main program": used by the Studio folder scan and by the build when the version
/// comes "from the program", so both always look at the same file.
/// </summary>
public static class MainProgramSelector
{
    /// <summary>
    /// Orders executables, most likely main program first: a name equal to <paramref name="preferredName"/> (the project or product
    /// name, spaces ignored), then the largest, then by path. Helper tools such as <c>createdump.exe</c> are left out.
    /// </summary>
    /// <typeparam name="T">The caller's file type.</typeparam>
    /// <param name="executables">Candidate .exe files.</param>
    /// <param name="path">Relative path of a candidate (any slash style).</param>
    /// <param name="size">Size of a candidate in bytes.</param>
    /// <param name="preferredName">Name the main program is most likely to have, or null.</param>
    /// <returns>The candidates in order.</returns>
    public static List<T> Order<T>(IEnumerable<T> executables, Func<T, string> path, Func<T, long> size, string? preferredName)
    {
        var wanted = Squash(preferredName);
        return executables
            .Where(e => !Path.GetFileName(path(e).Replace('\\', '/')).Equals("createdump.exe", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => wanted.Length > 0 && Squash(Path.GetFileNameWithoutExtension(path(e).Replace('\\', '/'))) == wanted ? 0 : 1)
            .ThenByDescending(size)
            .ThenBy(e => path(e), StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static string Squash(string? name) =>
        string.Concat((name ?? string.Empty).Where(char.IsLetterOrDigit)).ToUpperInvariant();
}
