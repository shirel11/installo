using System.Globalization;

namespace Installo.Studio.Theming;

/// <summary>The theme kinds of the host protocol.</summary>
public enum ThemeKind
{
    /// <summary>Light.</summary>
    Light,

    /// <summary>Dark.</summary>
    Dark,

    /// <summary>A Windows high contrast theme.</summary>
    HighContrast,
}

/// <summary>The theme payload of the host protocol: a kind and the 24 <c>--installo-*</c> variables.</summary>
internal sealed record ThemeMessage(ThemeKind Kind, IReadOnlyDictionary<string, string> Vars)
{
    /// <summary>The protocol name of the kind: <c>light</c>, <c>dark</c> or <c>highContrast</c>.</summary>
    public string KindName => Kind switch
    {
        ThemeKind.Dark => "dark",
        ThemeKind.HighContrast => "highContrast",
        _ => "light",
    };

    /// <summary>CSS that declares the variables on <c>:root</c>, so the first paint already matches.</summary>
    public string ToCss() =>
        ":root {\n" + string.Concat(Vars.Select(kv => $"  {kv.Key}: {kv.Value};\n")) + "}";
}

/// <summary>The Windows system colors a high contrast theme provides, as <c>#RRGGBB</c>.</summary>
internal sealed record HighContrastColors(
    string Window,
    string WindowText,
    string GrayText,
    string Highlight,
    string HighlightText,
    string HotTrack,
    string ButtonFace);

/// <summary>Maps the Windows theme (light, dark, high contrast, accent color) to the <c>--installo-*</c> variables.</summary>
internal static class ThemeMapper
{
    /// <summary>The 24 variable names of the protocol, in order.</summary>
    public static readonly IReadOnlyList<string> VarNames =
    [
        "--installo-bg", "--installo-fg", "--installo-bg-subtle", "--installo-bg-raised", "--installo-border",
        "--installo-accent", "--installo-accent-hover", "--installo-accent-fg", "--installo-focus", "--installo-link",
        "--installo-muted", "--installo-hover", "--installo-selection", "--installo-selection-fg",
        "--installo-input-bg", "--installo-input-fg", "--installo-input-border",
        "--installo-danger", "--installo-warning", "--installo-info", "--installo-success",
        "--installo-font-family", "--installo-font-size", "--installo-font-mono",
    ];

    /// <summary>Builds the theme message.</summary>
    /// <param name="kind">Light, dark or high contrast.</param>
    /// <param name="accent">The Windows accent color as <c>#RRGGBB</c>.</param>
    /// <param name="highContrast">The system colors; required when <paramref name="kind"/> is high contrast.</param>
    public static ThemeMessage Build(ThemeKind kind, string accent, HighContrastColors? highContrast = null)
    {
        var v = new Dictionary<string, string>();
        if (kind == ThemeKind.HighContrast)
        {
            HighContrastColors c = highContrast ?? new("#000000", "#FFFFFF", "#3FF23F", "#1AEBFF", "#000000", "#FFFF00", "#000000");
            v["--installo-bg"] = c.Window;
            v["--installo-fg"] = c.WindowText;
            v["--installo-bg-subtle"] = c.Window;
            v["--installo-bg-raised"] = c.ButtonFace;
            v["--installo-border"] = c.WindowText;
            v["--installo-accent"] = c.Highlight;
            v["--installo-accent-hover"] = c.HotTrack;
            v["--installo-accent-fg"] = c.HighlightText;
            v["--installo-focus"] = c.Highlight;
            v["--installo-link"] = c.HotTrack;
            v["--installo-muted"] = c.GrayText;
            v["--installo-hover"] = c.ButtonFace;
            v["--installo-selection"] = c.Highlight;
            v["--installo-selection-fg"] = c.HighlightText;
            v["--installo-input-bg"] = c.Window;
            v["--installo-input-fg"] = c.WindowText;
            v["--installo-input-border"] = c.WindowText;
            // High contrast themes have no semantic colors: text and icons carry the meaning.
            v["--installo-danger"] = c.WindowText;
            v["--installo-warning"] = c.WindowText;
            v["--installo-info"] = c.WindowText;
            v["--installo-success"] = c.WindowText;
        }
        else
        {
            bool dark = kind == ThemeKind.Dark;
            string bg = dark ? "#1F1F1F" : "#FFFFFF";
            string fg = dark ? "#F5F5F5" : "#242424";
            v["--installo-bg"] = bg;
            v["--installo-fg"] = fg;
            v["--installo-bg-subtle"] = dark ? "#2B2B2B" : "#F5F5F5";
            v["--installo-bg-raised"] = dark ? "#333333" : "#FFFFFF";
            v["--installo-border"] = dark ? "#424242" : "#E0E0E0";
            v["--installo-accent"] = accent;
            v["--installo-accent-hover"] = dark ? Mix(accent, "#FFFFFF", 0.15) : Mix(accent, "#000000", 0.15);
            v["--installo-accent-fg"] = Luminance(accent) > 0.5 ? "#000000" : "#FFFFFF";
            v["--installo-focus"] = dark ? Mix(accent, "#FFFFFF", 0.35) : accent;
            v["--installo-link"] = dark ? Mix(accent, "#FFFFFF", 0.45) : Mix(accent, "#000000", 0.1);
            v["--installo-muted"] = dark ? "#ADADAD" : "#616161";
            v["--installo-hover"] = dark ? "#383838" : "#F0F0F0";
            v["--installo-selection"] = Mix(bg, accent, dark ? 0.35 : 0.15);
            v["--installo-selection-fg"] = fg;
            v["--installo-input-bg"] = dark ? "#292929" : "#FFFFFF";
            v["--installo-input-fg"] = fg;
            v["--installo-input-border"] = dark ? "#8F8F8F" : "#8A8A8A";
            v["--installo-danger"] = dark ? "#F1707B" : "#C50F1F";
            v["--installo-warning"] = dark ? "#F7B955" : "#9D5D00";
            v["--installo-info"] = dark ? "#6CB8F6" : "#0F6CBD";
            v["--installo-success"] = dark ? "#6CCB5F" : "#107C10";
        }

        v["--installo-font-family"] = "\"Segoe UI Variable Text\", \"Segoe UI\", system-ui, sans-serif";
        v["--installo-font-size"] = "14px";
        v["--installo-font-mono"] = "\"Cascadia Mono\", Consolas, \"Courier New\", monospace";

        // Keep the documented order.
        var ordered = new Dictionary<string, string>();
        foreach (string name in VarNames)
        {
            ordered[name] = v[name];
        }

        return new ThemeMessage(kind, ordered);
    }

    /// <summary>Linear mix of two <c>#RRGGBB</c> colors; <paramref name="t"/> 0 gives <paramref name="a"/>, 1 gives <paramref name="b"/>.</summary>
    public static string Mix(string a, string b, double t)
    {
        (int r1, int g1, int b1) = Parse(a);
        (int r2, int g2, int b2) = Parse(b);
        int Lerp(int x, int y) => (int)Math.Round(x + ((y - x) * t));
        return $"#{Lerp(r1, r2):X2}{Lerp(g1, g2):X2}{Lerp(b1, b2):X2}";
    }

    /// <summary>Relative luminance (0 to 1) of a <c>#RRGGBB</c> color.</summary>
    public static double Luminance(string hex)
    {
        (int r, int g, int b) = Parse(hex);
        static double Channel(int c)
        {
            double s = c / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return (0.2126 * Channel(r)) + (0.7152 * Channel(g)) + (0.0722 * Channel(b));
    }

    private static (int R, int G, int B) Parse(string hex)
    {
        string h = hex.TrimStart('#');
        return (int.Parse(h[0..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(h[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
            int.Parse(h[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }
}
