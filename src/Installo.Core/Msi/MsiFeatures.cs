namespace Installo.Core.Msi;

/// <summary>One row of the Feature table.</summary>
/// <param name="Id">Feature id.</param>
/// <param name="Parent">Parent feature id, or null for a top level feature.</param>
/// <param name="Level">Install level; 0 means the feature is disabled.</param>
/// <param name="Required">True when the feature cannot be removed (msidbFeatureAttributesUIDisallowAbsent, 16).</param>
public sealed record MsiFeatureInfo(string Id, string? Parent, int Level, bool Required);

/// <summary>The features of an MSI and the files of their components, read with msi.dll (the package is never installed).</summary>
public sealed class MsiFeatureSet
{
    private readonly Dictionary<string, HashSet<string>> _featureComponents;
    private readonly Dictionary<string, HashSet<string>> _componentFiles;

    internal MsiFeatureSet(IReadOnlyList<MsiFeatureInfo> features, Dictionary<string, HashSet<string>> featureComponents, Dictionary<string, HashSet<string>> componentFiles)
    {
        Features = features;
        _featureComponents = featureComponents;
        _componentFiles = componentFiles;
    }

    /// <summary>Every feature in table order.</summary>
    public IReadOnlyList<MsiFeatureInfo> Features { get; }

    /// <summary>Features that can be removed and added again: not required and not disabled (Level above 0).</summary>
    public IReadOnlyList<string> OptionalFeatureIds =>
        Features.Where(f => !f.Required && f.Level > 0).Select(f => f.Id).ToList();

    /// <summary>
    /// Long file names (without folders) of the components that only the given features use. Removing exactly these
    /// features removes these files; a component that another feature also installs stays and is not listed.
    /// </summary>
    public IReadOnlyList<string> FilesOnlyIn(IEnumerable<string> featureIds)
    {
        var removed = new HashSet<string>(featureIds, StringComparer.Ordinal);
        var kept = _featureComponents.Where(p => !removed.Contains(p.Key)).SelectMany(p => p.Value).ToHashSet(StringComparer.Ordinal);
        var exclusive = _featureComponents.Where(p => removed.Contains(p.Key)).SelectMany(p => p.Value)
            .Where(c => !kept.Contains(c)).ToHashSet(StringComparer.Ordinal);
        return exclusive
            .SelectMany(c => _componentFiles.TryGetValue(c, out var files) ? files : [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>Reads the Feature, FeatureComponents and File tables of an MSI.</summary>
public static class MsiFeatures
{
    /// <summary>Opens <paramref name="msiPath"/> read-only and reads its features. Throws <see cref="MsiException"/> when the file is not a readable MSI.</summary>
    public static MsiFeatureSet Read(string msiPath)
    {
        using var db = MsiDatabase.OpenReadOnly(msiPath);
        var features = db.ReadRows("Feature", "Feature", "Feature_Parent", "Level", "Attributes")
            .Select(r => new MsiFeatureInfo(
                r[0] ?? "",
                string.IsNullOrEmpty(r[1]) ? null : r[1],
                int.TryParse(r[2], out var level) ? level : 0,
                int.TryParse(r[3], out var attributes) && (attributes & 16) != 0))
            .ToList();

        var featureComponents = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var r in db.ReadRows("FeatureComponents", "Feature_", "Component_"))
        {
            if (!featureComponents.TryGetValue(r[0] ?? "", out var set))
            {
                featureComponents[r[0] ?? ""] = set = new HashSet<string>(StringComparer.Ordinal);
            }

            set.Add(r[1] ?? "");
        }

        var componentFiles = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var r in db.ReadRows("File", "Component_", "FileName"))
        {
            // FileName is "short|long" when the short name differs.
            var name = r[1] ?? "";
            var bar = name.IndexOf('|');
            if (bar >= 0)
            {
                name = name[(bar + 1)..];
            }

            if (!componentFiles.TryGetValue(r[0] ?? "", out var set))
            {
                componentFiles[r[0] ?? ""] = set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            set.Add(name);
        }

        return new MsiFeatureSet(features, featureComponents, componentFiles);
    }
}
