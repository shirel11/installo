using Installo.Core.Detect;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>
/// Resolves a product version that is "from the program" (<c>from-assembly</c>) exactly once, so the file name, the
/// ProductVersion property, upgrade ranges, the updater and the bundle all use the same value. It never falls back to 0.0.0.
/// </summary>
public static class ProductVersionResolver
{
    /// <summary>
    /// Returns <paramref name="project"/> with the real version in <c>Product.Version</c> (and <c>VersionFromAssembly</c> cleared) when the
    /// YAML says <c>from-assembly</c>; the project unchanged otherwise. Returns null after reporting an error when the version cannot be read.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="report">Receives the diagnostics.</param>
    /// <returns>The project with a concrete version, or null on failure.</returns>
    public static InstalloProject? Apply(InstalloProject project, Action<Diagnostic> report)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(report);
        if (!project.Product.VersionFromAssembly)
        {
            return project;
        }

        var files = new List<Diagnostic>();
        var featureIds = project.Features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var first = project.Features.Count > 0 ? project.Features[0].Id : FeatureSpec.ImplicitId;
        var harvested = Harvester.Harvest(project, first, featureIds, files.Add);
        if (files.Any(d => d.Severity == Severity.Error))
        {
            // The build reports the harvest problems itself; the version cannot be known until the files are.
            foreach (var d in files)
            {
                report(d);
            }

            return null;
        }

        var version = Resolve(project, harvested, report);
        return version is null ? null : project with { Product = project.Product with { Version = version.Value, VersionFromAssembly = false } };
    }

    internal static MsiVersion? Resolve(InstalloProject project, IReadOnlyList<HarvestedFile> files, Action<Diagnostic> report)
    {
        if (!project.Product.VersionFromAssembly)
        {
            return project.Product.Version;
        }

        var source = MainProgram(project, files);
        if (source is null)
        {
            report(new Diagnostic(BuildCodes.VersionFromAssembly, Severity.Error,
                "product.version is 'from-assembly' but there is no shortcut target and no .exe among the installed files to read it from. Set an explicit version."));
            return null;
        }

        // Win32 FileVersion / ProductVersion, then the assembly version (also of the dll next to a managed apphost). 0.0.0.0 is not a version.
        var text = ExecutableVersionReader.Read(source.SourcePath)?.Version;
        if (text is null)
        {
            report(new Diagnostic(BuildCodes.VersionFromAssembly, Severity.Error, $"'{source.RelPath}' has no version resource, so product.version cannot be taken from it. Set an explicit version."));
            return null;
        }

        if (!MsiVersion.TryParse(text, out var parsed, out var error))
        {
            report(new Diagnostic(BuildCodes.VersionFromAssembly, Severity.Error, $"The version '{text}' of '{source.RelPath}' cannot be used as a product version: {error}"));
            return null;
        }

        // The 4th field is kept, so the MSI carries the program's exact version. A trailing .0 is dropped (1.2.3.0 is 1.2.3).
        if (parsed.Revision is > 0)
        {
            report(new Diagnostic(BuildCodes.VersionTrimmed, Severity.Info,
                $"The version '{text}' of '{source.RelPath}' has a 4th field. It is kept, but Windows Installer upgrades ignore it: raise one of the first three fields for an upgrade."));
            return parsed;
        }

        return new MsiVersion(parsed.Major, parsed.Minor, parsed.Build);
    }

    /// <summary>The main program: the first shortcut target that is installed, else the best executable by <see cref="MainProgramSelector"/>.</summary>
    private static HarvestedFile? MainProgram(InstalloProject project, IReadOnlyList<HarvestedFile> files)
    {
        foreach (var shortcut in project.Shortcuts)
        {
            var target = Names.NormalizeRelative(shortcut.Target);
            if (files.FirstOrDefault(f => string.Equals(f.RelPath, target, StringComparison.OrdinalIgnoreCase)) is { } hit)
            {
                return hit;
            }
        }

        var exes = files.Where(f => f.RelPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        return MainProgramSelector.Order(exes, f => f.RelPath, f => f.Size, project.Product.Name).FirstOrDefault();
    }
}
