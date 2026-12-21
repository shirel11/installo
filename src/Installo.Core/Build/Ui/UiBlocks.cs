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

    /// <summary>
    /// True when a page or a standard screen has <c>actions</c> rules, or a block has an <c>id</c>: <c>pages.json</c> is then written as version 4.
    /// The new block kinds (button, divider, callout, list), an <c>appearance</c> and a multiline field belong to the same version.
    /// </summary>
    public static bool ActionsUsed(IReadOnlyList<PageSpec> pages, UiSpec? ui) =>
        pages.Any(p => p.Rules is { Count: > 0 }) || ui?.Screens?.Any(s => s.Rules is { Count: > 0 }) == true || All(pages, ui).Any(IsVersion4Block)
        || pages.Any(p => p.Fields.Any(f => f.Type == FieldType.Multiline)) || BundledActions(pages, ui).Any() || FlowUsed(pages, ui);

    private static bool IsVersion4Block(BlockSpec b) => b.Id is not null || IsNewBlock(b);

    private static bool IsNewBlock(BlockSpec b) =>
        b.Appearance is not null || b.Kind is BlockKind.Button or BlockKind.Divider or BlockKind.Callout or BlockKind.List || b.Field?.Type == FieldType.Multiline;

    /// <summary>True when a page or screen has a block of the new kinds (button, divider, callout, list), a multiline field or an <c>appearance</c>: the classic dialogs cannot show them as written.</summary>
    public static bool NewBlocksUsed(IReadOnlyList<PageSpec> pages, UiSpec? ui) =>
        All(pages, ui).Any(IsNewBlock) || pages.Any(p => p.Fields.Any(f => f.Type == FieldType.Multiline));

    /// <summary>All rules of every page and screen, in the order of the file (pages first, then screens).</summary>
    public static IEnumerable<ScreenActionSpec> AllRules(IReadOnlyList<PageSpec> pages, UiSpec? ui) =>
        pages.SelectMany(p => p.Rules ?? []).Concat((ui?.Screens ?? []).SelectMany(s => s.Rules ?? []));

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

    /// <summary>True when a page or a standard screen is limited to a new install or an upgrade (<c>flow</c>): <c>pages.json</c> is then written as version 4.</summary>
    public static bool FlowUsed(IReadOnlyList<PageSpec> pages, UiSpec? ui) =>
        pages.Any(p => p.Flow != ScreenFlow.Both) || ui?.Screens?.Any(s => s.Flow != ScreenFlow.Both) == true;

    /// <summary>
    /// The fields whose value is remembered for the next upgrade: the fields of pages and screens that are shown in a new install only
    /// (<c>flow: install</c>), because an upgrade skips them and would otherwise fall back to the defaults. Password fields are never remembered.
    /// </summary>
    public static IReadOnlyList<FieldSpec> RememberedFields(IReadOnlyList<PageSpec> pages, UiSpec? ui)
    {
        var fields = pages.Where(p => p.Flow == ScreenFlow.Install).SelectMany(p => p.Fields)
            .Concat((ui?.Screens ?? []).Where(s => s.Flow == ScreenFlow.Install).SelectMany(s => BlockWalker.Flatten(s.Blocks ?? []))
                .Where(b => b.Kind == BlockKind.Field).Select(b => b.Field!));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return [.. fields.Where(f => f.Type != FieldType.Password && seen.Add(f.Id))];
    }

    /// <summary>Every <c>open</c> action (rules and footer buttons of pages and screens) whose value is a file carried in the installer (<c>${asset:Name}</c>).</summary>
    public static IEnumerable<ButtonActionSpec> BundledActions(IReadOnlyList<PageSpec> pages, UiSpec? ui)
    {
        var buttons = pages.SelectMany(p => p.Buttons ?? []).Concat((ui?.Screens ?? []).SelectMany(s => s.Buttons ?? [])).Select(b => b.Action);
        return AllRules(pages, ui).Select(r => r.Action).Concat(buttons).Where(a => a is { Kind: ButtonActionKind.Open, Bundled: true }).Select(a => a!);
    }

    /// <summary>
    /// The distinct files carried for <c>open: ${asset:Name}</c> actions, in the order they first appear (pages, then screens). The file at index <c>i</c>
    /// is embedded as the resource <see cref="BundledName"/> and the action in <c>pages.json</c> names that resource.
    /// </summary>
    public static IReadOnlyList<string> BundledPaths(IReadOnlyList<PageSpec> pages, UiSpec? ui, string projectDirectory)
    {
        var paths = new List<string>();
        foreach (var action in BundledActions(pages, ui))
        {
            var full = ResolvePath(projectDirectory, action.Value);
            if (!paths.Contains(full, StringComparer.OrdinalIgnoreCase))
            {
                paths.Add(full);
            }
        }

        return paths;
    }

    /// <summary>Resource name of the carried file at <paramref name="index"/>: <c>doc0.html</c>, <c>doc1.pdf</c>, ... (the extension of the file, lower case).</summary>
    public static string BundledName(int index, string fullPath) =>
        "doc" + index.ToString(System.Globalization.CultureInfo.InvariantCulture) + Path.GetExtension(fullPath).ToLowerInvariant();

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
