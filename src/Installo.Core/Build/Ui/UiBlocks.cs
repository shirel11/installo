using Installo.Core.Model;

namespace Installo.Core.Build.Ui;

/// <summary>Helpers for the blocks of custom pages and standard screens that the builder and the editor preview share.</summary>
internal static class UiBlocks
{
    /// <summary>
    /// True when the modern UI needs <c>pages.json</c> version 2: a page has blocks, a standard screen is edited, or the
    /// <c>features</c> screen is shown (<paramref name="features"/> given), or the launch checkbox is customized.
    /// </summary>
    public static bool Used(IReadOnlyList<PageSpec> pages, UiSpec? ui, IReadOnlyList<FeatureSpec>? features = null) =>
        pages.Any(p => p.Blocks is not null) || ui?.Screens is { Count: > 0 } || ui?.LaunchCustomized == true || FeatureScreen.Needed(features, ui);

    /// <summary>True when a page or a standard screen has footer <c>buttons</c>: <c>pages.json</c> is then written as version 3.</summary>
    public static bool ButtonsUsed(IReadOnlyList<PageSpec> pages, UiSpec? ui) =>
        pages.Any(p => p.Buttons is { Count: > 0 } || p.Card is not null) || ui?.Screens?.Any(s => s.Buttons is { Count: > 0 } || s.Card is not null) == true;

    /// <summary>Every block of every page and screen, nested ones included, pages first (YAML order) and then screens (canonical order).</summary>
    public static IEnumerable<BlockSpec> All(IReadOnlyList<PageSpec> pages, UiSpec? ui)
    {
        foreach (var page in pages.Where(p => p.Blocks is not null))
        {
            foreach (var block in BlockWalker.Flatten(page.Blocks!))
            {
                yield return block;
            }
        }

        foreach (var screen in ui?.Screens ?? [])
        {
            foreach (var block in BlockWalker.Flatten(screen.Blocks ?? []))
            {
                yield return block;
            }
        }
    }

    /// <summary>The fields found in the blocks of the standard screens.</summary>
    public static IReadOnlyList<FieldSpec> ScreenFields(UiSpec? ui) =>
        [.. (ui?.Screens ?? []).SelectMany(s => BlockWalker.Flatten(s.Blocks ?? [])).Where(b => b.Kind == BlockKind.Field).Select(b => b.Field!)];

    /// <summary>Full path of an image written in the YAML (relative to the YAML file).</summary>
    public static string ResolvePath(string projectDirectory, string path) =>
        Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(projectDirectory, path));

    /// <summary>
    /// The distinct image files in the order they first appear (pages, then screens). The file at index <c>i</c> is embedded as
    /// the resource <c>img{i}</c>, and the block <c>image</c> value in <c>pages.json</c> uses that name.
    /// </summary>
    public static IReadOnlyList<string> ImagePaths(IReadOnlyList<PageSpec> pages, UiSpec? ui, string projectDirectory)
    {
        var paths = new List<string>();
        foreach (var block in All(pages, ui).Where(b => b.Kind == BlockKind.Image && !string.IsNullOrEmpty(b.Image)))
        {
            var full = ResolvePath(projectDirectory, block.Image!);
            if (!paths.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                paths.Add(full);
            }
        }

        return paths;
    }

    /// <summary>Resource name of the image at <paramref name="index"/>.</summary>
    public static string ImageName(int index) => "img" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
