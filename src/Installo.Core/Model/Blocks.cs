namespace Installo.Core.Model;

/// <summary>Kind of a <see cref="BlockSpec"/>. See <c>docs/ui-blocks.md</c>.</summary>
public enum BlockKind
{
    /// <summary>Text.</summary>
    Text,
    /// <summary>An input (a public property).</summary>
    Field,
    /// <summary>A PNG image.</summary>
    Image,
    /// <summary>A link that opens an https address.</summary>
    Link,
    /// <summary>A button that runs a built-in check.</summary>
    Action,
    /// <summary>A framed group of blocks with a heading.</summary>
    Group,
    /// <summary>Two or three columns of blocks.</summary>
    Columns,
    /// <summary>Empty space.</summary>
    Spacer,
    /// <summary>A built-in part of a standard screen.</summary>
    Part,
}

/// <summary>
/// One piece of an installer screen (YAML <c>blocks:</c>). Only the members that belong to <see cref="Kind"/> are set.
/// </summary>
/// <param name="Kind">What the block is.</param>
public sealed record BlockSpec(BlockKind Kind)
{
    /// <summary>Text of a text block, label of a link, heading of a group.</summary>
    public string? Text { get; init; }

    /// <summary>Text style: <c>body</c>, <c>heading</c> or <c>note</c>.</summary>
    public string? Style { get; init; }

    /// <summary>Optional MSI condition under which the block is shown (not used by field and action blocks, which have their own).</summary>
    public string? When { get; init; }

    /// <summary>Image path as written in the YAML (relative to the YAML file).</summary>
    public string? Image { get; init; }

    /// <summary>Image height in pixels at 100% scale, or null for the natural size.</summary>
    public int? Height { get; init; }

    /// <summary>Image alignment: <c>start</c>, <c>center</c> or <c>end</c>.</summary>
    public string? Align { get; init; }

    /// <summary>Address of a link (https).</summary>
    public string? Url { get; init; }

    /// <summary>The input of a field block.</summary>
    public FieldSpec? Field { get; init; }

    /// <summary>The button of an action block.</summary>
    public PageActionSpec? Action { get; init; }

    /// <summary>Blocks of a group.</summary>
    public IReadOnlyList<BlockSpec> Blocks { get; init; } = [];

    /// <summary>Columns of a columns block, each a list of blocks.</summary>
    public IReadOnlyList<IReadOnlyList<BlockSpec>> Columns { get; init; } = [];

    /// <summary>Spacer size: <c>small</c>, <c>medium</c> or <c>large</c>.</summary>
    public string? Size { get; init; }

    /// <summary>Name of a built-in part, for example <c>licenseText</c>.</summary>
    public string? Part { get; init; }
}

/// <summary>Edits of one standard screen of the modern UI (YAML <c>ui.screens.&lt;name&gt;</c>).</summary>
/// <param name="Name">welcome, license, folder, features, ready, progress, finish, maint, fail or cancel.</param>
/// <param name="Title">Replaces the screen title, or null.</param>
/// <param name="Description">Replaces the text under the title, or null.</param>
/// <param name="Hidden">Skip the screen (welcome, folder, features and ready only).</param>
/// <param name="Blocks">Replaces the layout of the screen, or null for the default layout.</param>
/// <param name="Buttons">The footer buttons (YAML <c>buttons</c>), or null for the default set and order.</param>
public sealed record ScreenSpec(string Name, string? Title = null, string? Description = null, bool Hidden = false, IReadOnlyList<BlockSpec>? Blocks = null,
    IReadOnlyList<ButtonSpec>? Buttons = null)
{
    /// <summary>YAML <c>card</c>: put the blocks on the bordered card (true) or not (false); null: the default of the screen (true for license, features and custom pages, false for the others).</summary>
    public bool? Card { get; init; }
}

/// <summary>Block helpers shared by the parser, the builder and the preview.</summary>
public static class BlockWalker
{
    /// <summary>Names of the standard screens in canonical order.</summary>
    public static readonly IReadOnlyList<string> ScreenNames =
        ["welcome", "license", "folder", "features", "ready", "progress", "finish", "maint", "fail", "cancel"];

    /// <summary>Every block of the list and of all nested groups and columns, depth first, in layout order.</summary>
    public static IEnumerable<BlockSpec> Flatten(IEnumerable<BlockSpec> blocks)
    {
        foreach (var block in blocks)
        {
            yield return block;
            foreach (var inner in Flatten(block.Blocks))
            {
                yield return inner;
            }

            foreach (var column in block.Columns)
            {
                foreach (var inner in Flatten(column))
                {
                    yield return inner;
                }
            }
        }
    }
}
