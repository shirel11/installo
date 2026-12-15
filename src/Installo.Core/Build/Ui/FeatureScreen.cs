using Installo.Core.Model;

namespace Installo.Core.Build.Ui;

/// <summary>Rules of the standard <c>features</c> screen (docs/ui-blocks.md): it exists only when the end user has something to choose.</summary>
internal static class FeatureScreen
{
    /// <summary>Name of the screen in <c>ui.screens</c> and in <c>pages.json</c>.</summary>
    public const string Name = "features";

    /// <summary>
    /// True when the modern UI shows the selection screen: at least one feature is optional and visible, and the project does not hide the screen.
    /// </summary>
    public static bool Needed(IReadOnlyList<FeatureSpec>? features, UiSpec? ui) =>
        features is not null && FeatureSpec.HasUserChoice(features) && ui?.Screens?.FirstOrDefault(s => s.Name == Name)?.Hidden != true;

    /// <summary>
    /// Installed size in bytes of the files of each feature (the feature's own files, not those of its children). A feature without
    /// files is absent from the result.
    /// </summary>
    public static Dictionary<string, long> Sizes(IEnumerable<(string Feature, long Size)> files)
    {
        var sizes = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var (feature, size) in files)
        {
            sizes[feature] = sizes.GetValueOrDefault(feature) + size;
        }

        return sizes;
    }
}
