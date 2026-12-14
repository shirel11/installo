using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace Installo.VisualStudio.Core
{
    /// <summary>Theme kinds of the host protocol.</summary>
    public enum ThemeKind
    {
        /// <summary>Light theme.</summary>
        Light,

        /// <summary>Dark theme.</summary>
        Dark,

        /// <summary>High contrast theme.</summary>
        HighContrast,
    }

    /// <summary>Reads colors and fonts of the IDE. The Visual Studio implementation maps the keys to <c>EnvironmentColors</c> and <c>CommonControlsColors</c>.</summary>
    public interface IThemeSource
    {
        /// <summary>The color for a mapping key as <c>#RRGGBB</c>, or null when the IDE has no such color.</summary>
        string? GetColor(string key);

        /// <summary>The UI font family name, or null.</summary>
        string? GetFontFamily();

        /// <summary>The UI font size in pixels, or 0 when unknown.</summary>
        double GetFontSizePx();

        /// <summary>True when Windows high contrast is active.</summary>
        bool IsHighContrast { get; }
    }

    /// <summary>The theme payload of the host protocol.</summary>
    public sealed class ThemeMessage
    {
        /// <summary>Creates a theme.</summary>
        public ThemeMessage(ThemeKind kind, IReadOnlyDictionary<string, string> vars)
        {
            Kind = kind;
            Vars = vars;
        }

        /// <summary>The theme kind.</summary>
        public ThemeKind Kind { get; }

        /// <summary>The <c>--installo-*</c> variables.</summary>
        public IReadOnlyDictionary<string, string> Vars { get; }

        /// <summary>The protocol name of <see cref="Kind"/>.</summary>
        public string KindName
        {
            get
            {
                switch (Kind)
                {
                    case ThemeKind.Light: return "light";
                    case ThemeKind.HighContrast: return "highContrast";
                    default: return "dark";
                }
            }
        }

        /// <summary>The JSON object <c>{ kind, vars }</c>.</summary>
        public JObject ToJson()
        {
            var vars = new JObject();
            foreach (var kv in Vars)
            {
                vars[kv.Key] = kv.Value;
            }

            return new JObject { ["kind"] = KindName, ["vars"] = vars };
        }

        /// <summary>CSS text that declares the variables on <c>:root</c> (first paint, before the web UI applies a theme message).</summary>
        public string ToCss()
        {
            var sb = new System.Text.StringBuilder(":root {\n");
            foreach (var kv in Vars)
            {
                sb.Append("  ").Append(kv.Key).Append(": ").Append(kv.Value).Append(";\n");
            }

            return sb.Append('}').ToString();
        }
    }

    /// <summary>Builds the 24 <c>--installo-*</c> variables (the same names as the VS Code host) from an <see cref="IThemeSource"/>.</summary>
    public static class ThemeMapper
    {
        /// <summary>
        /// Variable name to IDE color key. Keys are resolved by the Visual Studio theme source.
        /// A null key means the value always comes from the fallback palette (status colors the IDE has no counterpart for).
        /// </summary>
        public static readonly IReadOnlyDictionary<string, string?> ColorKeys = new Dictionary<string, string?>
        {
            ["--installo-bg"] = "EnvironmentColors.ToolWindowBackground",
            ["--installo-fg"] = "EnvironmentColors.ToolWindowText",
            ["--installo-bg-subtle"] = "EnvironmentColors.EnvironmentBackground",
            ["--installo-bg-raised"] = "EnvironmentColors.CommandBarMenuBackgroundGradientBegin",
            ["--installo-border"] = "EnvironmentColors.ToolWindowBorder",
            ["--installo-accent"] = "CommonControlsColors.ButtonDefault",
            ["--installo-accent-hover"] = "CommonControlsColors.ButtonHover",
            ["--installo-accent-fg"] = "CommonControlsColors.ButtonDefaultText",
            ["--installo-focus"] = "CommonControlsColors.FocusVisual",
            ["--installo-link"] = "EnvironmentColors.PanelHyperlink",
            ["--installo-muted"] = "EnvironmentColors.SystemGrayText",
            ["--installo-hover"] = "EnvironmentColors.CommandBarHover",
            ["--installo-selection"] = "EnvironmentColors.CommandBarSelected",
            ["--installo-selection-fg"] = "EnvironmentColors.CommandBarTextSelected",
            ["--installo-input-bg"] = "CommonControlsColors.TextBoxBackground",
            ["--installo-input-fg"] = "CommonControlsColors.TextBoxText",
            ["--installo-input-border"] = "CommonControlsColors.TextBoxBorder",
            ["--installo-danger"] = null,
            ["--installo-warning"] = null,
            ["--installo-info"] = null,
            ["--installo-success"] = null,
        };

        /// <summary>The three font variables.</summary>
        public static readonly IReadOnlyList<string> FontVars = new[] { "--installo-font-family", "--installo-font-size", "--installo-font-mono" };

        /// <summary>All 24 variable names, colors first, then fonts.</summary>
        public static IReadOnlyList<string> AllVariableNames
        {
            get
            {
                var all = new List<string>(ColorKeys.Keys);
                all.AddRange(FontVars);
                return all;
            }
        }

        private const string DefaultFamily = "\"Segoe UI\", system-ui, sans-serif";
        private const string DefaultMono = "\"Cascadia Mono\", Consolas, monospace";

        private static readonly Dictionary<string, string> LightFallback = new Dictionary<string, string>
        {
            ["--installo-bg"] = "#ffffff",
            ["--installo-fg"] = "#1e1e1e",
            ["--installo-bg-subtle"] = "#f3f3f3",
            ["--installo-bg-raised"] = "#ffffff",
            ["--installo-border"] = "#d0d0d0",
            ["--installo-accent"] = "#0f6cbd",
            ["--installo-accent-hover"] = "#115ea3",
            ["--installo-accent-fg"] = "#ffffff",
            ["--installo-focus"] = "#005fb8",
            ["--installo-link"] = "#0066b8",
            ["--installo-muted"] = "#616161",
            ["--installo-hover"] = "#e8e8e8",
            ["--installo-selection"] = "#cce4f7",
            ["--installo-selection-fg"] = "#1e1e1e",
            ["--installo-input-bg"] = "#ffffff",
            ["--installo-input-fg"] = "#1e1e1e",
            ["--installo-input-border"] = "#8a8a8a",
            ["--installo-danger"] = "#c42b1c",
            ["--installo-warning"] = "#9d5d00",
            ["--installo-info"] = "#005fb8",
            ["--installo-success"] = "#107c10",
        };

        private static readonly Dictionary<string, string> DarkFallback = new Dictionary<string, string>
        {
            ["--installo-bg"] = "#1f1f1f",
            ["--installo-fg"] = "#e6e6e6",
            ["--installo-bg-subtle"] = "#181818",
            ["--installo-bg-raised"] = "#2b2b2b",
            ["--installo-border"] = "#3c3c3c",
            ["--installo-accent"] = "#0078d4",
            ["--installo-accent-hover"] = "#1a86d9",
            ["--installo-accent-fg"] = "#ffffff",
            ["--installo-focus"] = "#4cc2ff",
            ["--installo-link"] = "#4daafc",
            ["--installo-muted"] = "#9d9d9d",
            ["--installo-hover"] = "#2a2d2e",
            ["--installo-selection"] = "#04395e",
            ["--installo-selection-fg"] = "#ffffff",
            ["--installo-input-bg"] = "#313131",
            ["--installo-input-fg"] = "#e6e6e6",
            ["--installo-input-border"] = "#6b6b6b",
            ["--installo-danger"] = "#f1707b",
            ["--installo-warning"] = "#cca700",
            ["--installo-info"] = "#4daafc",
            ["--installo-success"] = "#6ccb5f",
        };

        /// <summary>Builds the theme message. Missing IDE colors fall back to a light or dark palette chosen from the background.</summary>
        public static ThemeMessage Build(IThemeSource source)
        {
            var bg = source.GetColor(ColorKeys["--installo-bg"]!);
            var kind = source.IsHighContrast ? ThemeKind.HighContrast : (IsDark(bg) ? ThemeKind.Dark : ThemeKind.Light);
            var fallback = kind == ThemeKind.Light ? LightFallback : DarkFallback;

            var vars = new Dictionary<string, string>();
            foreach (var kv in ColorKeys)
            {
                string? value = null;
                if (kv.Value != null)
                {
                    value = source.GetColor(kv.Value);
                }

                vars[kv.Key] = NormalizeColor(value) ?? fallback[kv.Key];
            }

            var family = source.GetFontFamily();
            vars["--installo-font-family"] = string.IsNullOrWhiteSpace(family) ? DefaultFamily : "\"" + family!.Replace("\"", string.Empty) + "\", " + "system-ui, sans-serif";
            var size = source.GetFontSizePx();
            vars["--installo-font-size"] = (size >= 8 && size <= 40 ? size : 13).ToString("0.##", CultureInfo.InvariantCulture) + "px";
            vars["--installo-font-mono"] = DefaultMono;
            return new ThemeMessage(kind, vars);
        }

        /// <summary>Accepts <c>#RRGGBB</c> and returns it lower case; anything else (including CSS injection attempts) returns null.</summary>
        public static string? NormalizeColor(string? value)
        {
            if (value == null || value.Length != 7 || value[0] != '#')
            {
                return null;
            }

            for (var i = 1; i < 7; i++)
            {
                if (!Uri.IsHexDigit(value[i]))
                {
                    return null;
                }
            }

            return value.ToLowerInvariant();
        }

        /// <summary>True when the color is dark (relative luminance below one half). Unknown colors count as dark.</summary>
        public static bool IsDark(string? color)
        {
            var c = NormalizeColor(color);
            if (c == null)
            {
                return true;
            }

            var r = int.Parse(c.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var g = int.Parse(c.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            var b = int.Parse(c.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255.0 < 0.5;
        }
    }
}

