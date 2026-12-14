using System.Collections.Generic;
using System.Linq;
using Installo.VisualStudio.Core;
using Xunit;

namespace Installo.VisualStudio.Tests
{
    public class ThemeMapperTests
    {
        private sealed class FakeTheme : IThemeSource
        {
            public Dictionary<string, string> Colors { get; } = new Dictionary<string, string>();
            public string? Family { get; set; }
            public double Size { get; set; }
            public bool IsHighContrast { get; set; }

            public string? GetColor(string key) => Colors.TryGetValue(key, out var v) ? v : null;
            public string? GetFontFamily() => Family;
            public double GetFontSizePx() => Size;
        }

        // The exact set of names the VS Code host sends (src/hosts/vscode/src/theme.ts).
        private static readonly string[] ExpectedNames =
        {
            "--installo-bg", "--installo-fg", "--installo-bg-subtle", "--installo-bg-raised", "--installo-border",
            "--installo-accent", "--installo-accent-hover", "--installo-accent-fg", "--installo-focus", "--installo-link",
            "--installo-muted", "--installo-hover", "--installo-selection", "--installo-selection-fg",
            "--installo-input-bg", "--installo-input-fg", "--installo-input-border",
            "--installo-danger", "--installo-warning", "--installo-info", "--installo-success",
            "--installo-font-family", "--installo-font-size", "--installo-font-mono",
        };

        [Fact]
        public void DeclaresTheSame24NamesAsTheVsCodeHost()
        {
            Assert.Equal(24, ThemeMapper.AllVariableNames.Count);
            Assert.Equal(ExpectedNames.OrderBy(n => n), ThemeMapper.AllVariableNames.OrderBy(n => n));
        }

        [Fact]
        public void BuildsAllVariablesEvenWhenTheIdeKnowsNothing()
        {
            var theme = ThemeMapper.Build(new FakeTheme());
            Assert.Equal(24, theme.Vars.Count);
            Assert.All(theme.Vars.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
        }

        [Fact]
        public void UsesIdeColorsAndNormalizesCase()
        {
            var src = new FakeTheme();
            src.Colors["EnvironmentColors.ToolWindowBackground"] = "#FFFFFF";
            src.Colors["EnvironmentColors.ToolWindowText"] = "#000000";
            var theme = ThemeMapper.Build(src);
            Assert.Equal("#ffffff", theme.Vars["--installo-bg"]);
            Assert.Equal("#000000", theme.Vars["--installo-fg"]);
            Assert.Equal(ThemeKind.Light, theme.Kind);
            Assert.Equal("light", theme.KindName);
        }

        [Fact]
        public void DarkBackgroundGivesDarkKindAndDarkFallbacks()
        {
            var src = new FakeTheme();
            src.Colors["EnvironmentColors.ToolWindowBackground"] = "#1f1f1f";
            var theme = ThemeMapper.Build(src);
            Assert.Equal(ThemeKind.Dark, theme.Kind);
            Assert.Equal("#f1707b", theme.Vars["--installo-danger"]);
        }

        [Fact]
        public void HighContrastWins()
        {
            var src = new FakeTheme { IsHighContrast = true };
            src.Colors["EnvironmentColors.ToolWindowBackground"] = "#ffffff";
            Assert.Equal("highContrast", ThemeMapper.Build(src).KindName);
        }

        [Theory]
        [InlineData("red")]
        [InlineData("#12345")]
        [InlineData("#12345g")]
        [InlineData("#123456; } body { display:none")]
        [InlineData("")]
        public void RejectsMalformedColors(string bad)
        {
            var src = new FakeTheme();
            src.Colors["EnvironmentColors.ToolWindowBackground"] = "#202020";
            src.Colors["EnvironmentColors.ToolWindowText"] = bad;
            var theme = ThemeMapper.Build(src);
            Assert.Matches("^#[0-9a-f]{6}$", theme.Vars["--installo-fg"]);
        }

        [Fact]
        public void FontsAreQuotedAndSizeIsClamped()
        {
            var theme = ThemeMapper.Build(new FakeTheme { Family = "Segoe \"UI\" Variable", Size = 12 });
            Assert.StartsWith("\"Segoe UI Variable\"", theme.Vars["--installo-font-family"]);
            Assert.Equal("12px", theme.Vars["--installo-font-size"]);
            Assert.Equal("13px", ThemeMapper.Build(new FakeTheme { Size = 500 }).Vars["--installo-font-size"]);
        }

        [Fact]
        public void JsonAndCssCarryEveryVariable()
        {
            var theme = ThemeMapper.Build(new FakeTheme());
            var json = theme.ToJson();
            Assert.Equal("dark", (string?)json["kind"]);
            Assert.Equal(24, ((Newtonsoft.Json.Linq.JObject)json["vars"]!).Count);
            var css = theme.ToCss();
            foreach (var name in ExpectedNames)
            {
                Assert.Contains(name + ":", css);
            }
        }

        [Fact]
        public void EveryMappedKeyIsUnique()
        {
            var keys = ThemeMapper.ColorKeys.Values.Where(v => v != null).ToList();
            Assert.Equal(keys.Count, keys.Distinct().Count());
        }
    }
}

namespace Installo.VisualStudio.Tests
{
    public class ThemeSourceDriftTests
    {
        private static string FindUp(string relative)
        {
            var dir = new System.IO.DirectoryInfo(System.AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                var candidate = System.IO.Path.Combine(dir.FullName, relative);
                if (System.IO.File.Exists(candidate))
                {
                    return candidate;
                }

                dir = dir.Parent;
            }

            throw new System.IO.FileNotFoundException(relative);
        }

        [Fact]
        public void EveryMapperKeyIsResolvedByTheVisualStudioThemeSource()
        {
            // VsThemeSource.cs needs the VS SDK, so the test reads its text: a key missing there would silently fall back to the default palette.
            var text = System.IO.File.ReadAllText(FindUp(System.IO.Path.Combine("Installo.VisualStudio", "VsThemeSource.cs")));
            foreach (var key in Installo.VisualStudio.Core.ThemeMapper.ColorKeys.Values.Where(v => v != null))
            {
                Assert.Contains("[\"" + key + "\"]", text);
            }
        }
    }
}
