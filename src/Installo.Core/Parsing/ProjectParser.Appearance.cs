using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the 'appearance' map of a block. Which keys apply to which block, and their ranges, are in AppearanceRules and docs/ui-blocks.md ("Appearance").
public static partial class ProjectParser
{
    private static readonly Regex HexColor = new("^#[0-9A-Fa-f]{6}$", RegexOptions.CultureInvariant);

    private static string AppearanceLabel(BlockKind kind, string? part) =>
        kind == BlockKind.Part ? $"part '{part}'" : kind.ToString().ToLowerInvariant();

    /// <summary>Reads the value of an <c>appearance</c> key. Returns null when there is none, or when it has no valid key.</summary>
    /// <param name="ctx">Parse context.</param>
    /// <param name="node">The value of <c>appearance</c>, or null.</param>
    /// <param name="kind">The kind of block that carries it.</param>
    /// <param name="part">The part name of a part block.</param>
    private static BlockAppearance? ReadAppearance(ParseContext ctx, YamlNode? node, BlockKind kind, string? part = null)
    {
        if (node is null)
        {
            return null;
        }

        if (node is not YamlMappingNode mapping)
        {
            ctx.Error(ParseCodes.WrongType, "'appearance' must be a mapping (key: value pairs).", node);
            return null;
        }

        var applicable = AppearanceRules.KeysFor(kind, part);
        var label = AppearanceLabel(kind, part);
        var map = new MapReader(ctx, mapping, "appearance", [.. AppearanceRules.AllKeys]);
        var result = new BlockAppearance();
        foreach (var key in AppearanceRules.AllKeys)
        {
            if (map.Get(key) is not { } valueNode)
            {
                continue;
            }

            if (applicable is null || !applicable.Contains(key))
            {
                ctx.Error(AppearanceParseCodes.InapplicableKey,
                    $"'appearance.{key}' does not apply to a {label} block." + (applicable is { Count: > 0 } ? $" Keys that apply: {string.Join(", ", applicable)}." : ""), valueNode);
                continue;
            }

            result = ReadAppearanceKey(ctx, map, key, valueNode, label, result);
        }

        return result.IsEmpty ? null : result;
    }

    private static BlockAppearance ReadAppearanceKey(ParseContext ctx, MapReader map, string key, YamlNode node, string label, BlockAppearance result)
    {
        switch (key)
        {
            case "italic":
                return result with { Italic = map.Bool(key, false) };
            case "underline":
                return result with { Underline = map.Bool(key, false) };
        }

        var text = map.String(key, allowEmpty: true);
        if (text is null)
        {
            return result; // not a scalar: already reported
        }

        void Bad(string expected) =>
            ctx.Error(AppearanceParseCodes.InvalidValue, $"'appearance.{key}' of a {label} block must be {expected}, not '{text}'.", node);

        switch (key)
        {
            case "weight":
                if (AppearanceRules.Weights.Contains(text))
                {
                    return result with { Weight = text };
                }

                Bad(string.Join(", ", AppearanceRules.Weights));
                return result;
            case "align":
                if (AppearanceRules.Alignments.Contains(text))
                {
                    return result with { Align = text };
                }

                Bad(string.Join(", ", AppearanceRules.Alignments));
                return result;
            case "color" or "background" or "border":
                if (!HexColor.IsMatch(text) && !AppearanceRules.ThemeColors.Contains(text))
                {
                    Bad($"#RRGGBB or one of {string.Join(", ", AppearanceRules.ThemeColors)}");
                    return result;
                }

                text = HexColor.IsMatch(text) ? text.ToUpperInvariant() : text;
                return key switch
                {
                    "color" => result with { Color = text },
                    "background" => result with { Background = text },
                    _ => result with { Border = text },
                };
        }

        var (min, max) = AppearanceRules.Range(key);
        var ok = double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            && number >= min && number <= max && (key == "size" || number == Math.Floor(number));
        if (!ok)
        {
            Bad($"a {(key == "size" ? "number" : "whole number")} from {min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}");
            return result;
        }

        var whole = (int)number;
        return key switch
        {
            "size" => result with { Size = number },
            "borderWidth" => result with { BorderWidth = whole },
            "radius" => result with { Radius = whole },
            "padding" => result with { Padding = whole },
            "width" => result with { Width = whole },
            "spaceBefore" => result with { SpaceBefore = whole },
            _ => result with { SpaceAfter = whole },
        };
    }
}
