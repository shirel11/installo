using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>A file found on disk that will be installed.</summary>
/// <param name="SourcePath">Full path on disk.</param>
/// <param name="RelPath">Path relative to the install directory, with backslashes.</param>
/// <param name="Feature">Owning feature id.</param>
/// <param name="Size">File size in bytes.</param>
internal sealed record HarvestedFile(string SourcePath, string RelPath, string Feature, long Size);

/// <summary>Resolves the <c>files</c> sets of a project to concrete files.</summary>
internal static class Harvester
{
    /// <summary>
    /// Resolves every file set (folder, single file or glob, minus excludes). Problems are reported through
    /// <paramref name="report"/>. The result is sorted by target path and free of duplicate targets.
    /// </summary>
    public static List<HarvestedFile> Harvest(InstalloProject project, string firstFeature, ISet<string> featureIds, Action<Diagnostic> report,
        CancellationToken cancellationToken = default)
    {
        var all = new List<HarvestedFile>();
        foreach (var set in project.Files)
        {
            // Every problem of this file set points at its entry in the YAML file.
            var location = project.Locations.Find(set);
            void ReportHere(Diagnostic d) => report(location is null ? d : d with { Location = d.Location ?? location });

            var feature = set.Feature ?? firstFeature;
            if (!featureIds.Contains(feature))
            {
                ReportHere(new Diagnostic(BuildCodes.InvalidProduct, Severity.Error, $"File set '{set.Source}' refers to unknown feature '{feature}'."));
                continue;
            }

            HarvestSet(project.ProjectDirectory, set, feature, all, ReportHere, cancellationToken);
        }

        var seen = new Dictionary<string, HarvestedFile>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<HarvestedFile>();
        foreach (var file in all)
        {
            if (seen.TryGetValue(file.RelPath, out var first))
            {
                report(new Diagnostic(BuildCodes.DuplicateTarget, Severity.Error,
                    $"Two files would be installed to '{file.RelPath}': '{first.SourcePath}' and '{file.SourcePath}'. " +
                    "Narrow the sources, add an exclude, or give one file set a different 'target' folder."));
                continue;
            }

            seen[file.RelPath] = file;
            unique.Add(file);
        }

        unique.Sort((a, b) =>
        {
            var c = string.Compare(a.RelPath, b.RelPath, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.RelPath, b.RelPath);
        });
        return unique;
    }

    internal static void HarvestSet(string projectDirectory, FileSet set, string feature, List<HarvestedFile> result, Action<Diagnostic> report,
        CancellationToken cancellationToken = default)
    {
        if (!TryNormalizeTarget(set.Target, out var target))
        {
            report(new Diagnostic(BuildCodes.InvalidTarget, Severity.Error,
                $"The target folder '{set.Target}' of file set '{set.Source}' is not valid. Use a relative folder such as 'config' or 'bin\\plugins' without '..', drive letters or special characters."));
            return;
        }

        var source = set.Source.Trim();
        var path = Path.IsPathRooted(source) ? source : Path.Combine(projectDirectory, source);
        path = path.Replace('/', '\\');

        string baseDirectory;
        Func<string, bool> include;
        if (source.IndexOfAny(['*', '?']) >= 0)
        {
            var segments = path.Split('\\');
            var firstWild = Array.FindIndex(segments, s => s.IndexOfAny(['*', '?']) >= 0);
            baseDirectory = firstWild == 0 ? "." : string.Join('\\', segments[..firstWild]);
            var pattern = Glob.Include(string.Join('/', segments[firstWild..]));
            include = pattern.IsMatch;
            if (!Directory.Exists(baseDirectory))
            {
                report(new Diagnostic(BuildCodes.MissingSource, Severity.Error,
                    $"Source '{set.Source}': the folder '{baseDirectory}' does not exist. Paths are relative to the YAML file."));
                return;
            }
        }
        else if (Directory.Exists(path))
        {
            baseDirectory = path;
            include = _ => true;
        }
        else if (File.Exists(path))
        {
            baseDirectory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            var name = Path.GetFileName(path);
            include = rel => string.Equals(rel, name, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            report(new Diagnostic(BuildCodes.MissingSource, Severity.Error,
                $"Source '{set.Source}' was not found (looked for '{Path.GetFullPath(path)}'). Paths are relative to the YAML file."));
            return;
        }

        baseDirectory = Path.GetFullPath(baseDirectory);
        var excludes = set.Exclude.Select(Glob.Exclude).ToList();
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = false };
        var before = result.Count;
        try
        {
            foreach (var file in new DirectoryInfo(baseDirectory).EnumerateFiles("*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var rel = Path.GetRelativePath(baseDirectory, file.FullName).Replace('\\', '/');
                if (!include(rel) || excludes.Any(e => e.IsMatch(rel)))
                {
                    continue;
                }

                var targetPath = target.Length == 0 ? rel.Replace('/', '\\') : target + "\\" + rel.Replace('/', '\\');
                if (file.Length > int.MaxValue)
                {
                    report(new Diagnostic(BuildCodes.FileTooLarge, Severity.Error,
                        $"'{file.FullName}' is {file.Length} bytes; Windows Installer supports files up to 2147483647 bytes."));
                    continue;
                }

                result.Add(new HarvestedFile(file.FullName, targetPath, feature, file.Length));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            report(new Diagnostic(BuildCodes.FileUnreadable, Severity.Error, $"Source '{set.Source}' could not be read: {ex.Message}"));
            return;
        }

        if (result.Count == before)
        {
            report(new Diagnostic(BuildCodes.EmptyMatch, Severity.Error,
                $"Source '{set.Source}' matched no files{(set.Exclude.Count > 0 ? " (after applying 'exclude')" : "")}. Check the path or pattern; it is relative to the YAML file."));
        }
    }

    private static bool TryNormalizeTarget(string target, out string normalized)
    {
        normalized = "";
        if (Path.IsPathRooted(target) || target.Contains(':'))
        {
            return false;
        }

        var segments = target.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (!segments.All(Names.IsValidSegment))
        {
            return false;
        }

        normalized = string.Join('\\', segments);
        return true;
    }
}
