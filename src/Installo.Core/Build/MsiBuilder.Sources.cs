using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

public static partial class MsiBuilder
{
    /// <summary>
    /// Full paths of every source file the project would package, in build order. Used to sign binaries
    /// before they go into the cabinet. Harvest problems come back in <paramref name="diagnostics"/>.
    /// </summary>
    public static IReadOnlyList<string> ResolveSourceFiles(InstalloProject project, out IReadOnlyList<Diagnostic> diagnostics, CancellationToken cancellationToken = default)
    {
        var found = new List<Diagnostic>();
        var featureIds = project.Features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        string first = project.Features.Count > 0 ? project.Features[0].Id : FeatureSpec.ImplicitId;
        var files = Harvester.Harvest(project, first, featureIds, found.Add, cancellationToken: cancellationToken);
        diagnostics = found;
        return files.Select(f => f.SourcePath).ToList();
    }
}
