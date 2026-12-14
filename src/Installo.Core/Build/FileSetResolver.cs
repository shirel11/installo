using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>A file that a <c>files:</c> rule would include.</summary>
/// <param name="Path">Path relative to the rule's base folder, with forward slashes.</param>
/// <param name="Size">Size in bytes.</param>
public sealed record ResolvedFile(string Path, long Size);

/// <summary>Lists what one <c>files:</c> rule matches, with the same code the build uses.</summary>
public static class FileSetResolver
{
    /// <summary>
    /// Expands a folder, single file or glob <paramref name="source"/> minus <paramref name="exclude"/> patterns.
    /// Relative sources resolve against <paramref name="projectDirectory"/>. A source that matches nothing gives an empty list.
    /// </summary>
    public static IReadOnlyList<ResolvedFile> Resolve(string projectDirectory, string source, IReadOnlyList<string> exclude)
    {
        var found = new List<HarvestedFile>();
        Harvester.HarvestSet(projectDirectory, new FileSet(source, "", exclude), "main", found, _ => { });
        return found
            .Select(f => new ResolvedFile(f.RelPath.Replace('\\', '/'), f.Size))
            .OrderBy(f => f.Path, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
