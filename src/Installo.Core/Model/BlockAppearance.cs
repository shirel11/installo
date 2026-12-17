namespace Installo.Core.Model;

/// <summary>
/// The <c>appearance</c> map of a block (docs/ui-blocks.md, "Appearance"). Every member is optional; null means the look the block has without it.
/// Colors are <c>#RRGGBB</c> or a theme name (<c>accent</c>, <c>text</c>, <c>dim</c>, <c>success</c>, <c>warning</c>, <c>danger</c>).
/// </summary>
public sealed record BlockAppearance
{
    /// <summary>Text size in points (8 to 48).</summary>
    public double? Size { get; init; }

    /// <summary><c>normal</c>, <c>semibold</c> or <c>bold</c>.</summary>
    public string? Weight { get; init; }

    /// <summary>Italic text.</summary>
    public bool? Italic { get; init; }

    /// <summary>Underlined text.</summary>
    public bool? Underline { get; init; }

    /// <summary>Text color (for a divider: the line color).</summary>
    public string? Color { get; init; }

    /// <summary>Fill color of the box.</summary>
    public string? Background { get; init; }

    /// <summary>Border color of the box.</summary>
    public string? Border { get; init; }

    /// <summary>Border width in DIPs (0 to 4).</summary>
    public int? BorderWidth { get; init; }

    /// <summary>Corner radius in DIPs (0 to 24).</summary>
    public int? Radius { get; init; }

    /// <summary>Space between the border and the content in DIPs (0 to 32).</summary>
    public int? Padding { get; init; }

    /// <summary><c>start</c>, <c>center</c> or <c>end</c> (start and end follow the reading direction).</summary>
    public string? Align { get; init; }

    /// <summary>Width as a percentage of the column (10 to 100).</summary>
    public int? Width { get; init; }

    /// <summary>Extra space above the block in DIPs (0 to 64), on top of the standard 8.</summary>
    public int? SpaceBefore { get; init; }

    /// <summary>Extra space below the block in DIPs (0 to 64), on top of the standard 8.</summary>
    public int? SpaceAfter { get; init; }

    /// <summary>True when no key is set.</summary>
    public bool IsEmpty => this == new BlockAppearance();
}

/// <summary>The keys of <see cref="BlockAppearance"/> that apply to each block kind, and their ranges (the table of docs/ui-blocks.md).</summary>
public static class AppearanceRules
{
    /// <summary>Keys of the text group.</summary>
    public static readonly IReadOnlyList<string> TextKeys = ["size", "weight", "italic", "underline", "color"];

    /// <summary>Keys of the box group.</summary>
    public static readonly IReadOnlyList<string> BoxKeys = ["background", "border", "borderWidth", "radius", "padding"];

    /// <summary>Keys of the layout group.</summary>
    public static readonly IReadOnlyList<string> LayoutKeys = ["align", "width", "spaceBefore", "spaceAfter"];

    /// <summary>All keys in the order the contract lists them.</summary>
    public static readonly IReadOnlyList<string> AllKeys = [.. TextKeys, .. BoxKeys, .. LayoutKeys];

    /// <summary>Theme color names; they follow the light and the dark theme.</summary>
    public static readonly IReadOnlyList<string> ThemeColors = ["accent", "text", "dim", "success", "warning", "danger"];

    /// <summary>Valid text weights.</summary>
    public static readonly IReadOnlyList<string> Weights = ["normal", "semibold", "bold"];

    /// <summary>Valid alignments.</summary>
    public static readonly IReadOnlyList<string> Alignments = ["start", "center", "end"];

    /// <summary>Parts that carry text (they take the text keys and <c>align</c>); the other parts take only the space keys.</summary>
    public static readonly IReadOnlyList<string> TextParts = ["title", "subtitle", "hint", "upgradeNotice", "resultMessage", "progressStatus"];

    /// <summary>Inclusive range of a numeric key.</summary>
    public static (double Min, double Max) Range(string key) => key switch
    {
        "size" => (8, 48),
        "borderWidth" => (0, 4),
        "radius" => (0, 24),
        "padding" => (0, 32),
        "width" => (10, 100),
        _ => (0, 64), // spaceBefore, spaceAfter
    };

    /// <summary>The keys that apply to a block, or null when the block takes no <c>appearance</c> at all (the test button, <c>action</c>).</summary>
    /// <param name="kind">The block kind.</param>
    /// <param name="part">The part name, for <see cref="BlockKind.Part"/>.</param>
    public static IReadOnlyList<string>? KeysFor(BlockKind kind, string? part = null) => kind switch
    {
        BlockKind.Text or BlockKind.Link or BlockKind.List or BlockKind.Callout => AllKeys,
        BlockKind.Button => [.. TextKeys, "background", "border", "borderWidth", "radius", .. LayoutKeys],
        BlockKind.Field => [.. TextKeys, "width", "spaceBefore", "spaceAfter"],
        BlockKind.Image => ["border", "borderWidth", "radius", "align", "spaceBefore", "spaceAfter"],
        BlockKind.Group => [.. TextKeys, .. BoxKeys, "width", "spaceBefore", "spaceAfter"],
        BlockKind.Columns or BlockKind.Spacer => ["spaceBefore", "spaceAfter"],
        BlockKind.Divider => ["color", "spaceBefore", "spaceAfter"],
        BlockKind.Part => part is not null && TextParts.Contains(part) ? [.. TextKeys, "align", "spaceBefore", "spaceAfter"] : ["spaceBefore", "spaceAfter"],
        _ => null,
    };
}
