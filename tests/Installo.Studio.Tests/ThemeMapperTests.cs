using Installo.Studio.Theming;

namespace Installo.Studio.Tests;

public class ThemeMapperTests
{
    private static readonly string[] Expected =
    [
        "--installo-bg", "--installo-fg", "--installo-bg-subtle", "--installo-bg-raised", "--installo-border",
        "--installo-accent", "--installo-accent-hover", "--installo-accent-fg", "--installo-focus", "--installo-link",
        "--installo-muted", "--installo-hover", "--installo-selection", "--installo-selection-fg",
        "--installo-input-bg", "--installo-input-fg", "--installo-input-border",
        "--installo-danger", "--installo-warning", "--installo-info", "--installo-success",
        "--installo-font-family", "--installo-font-size", "--installo-font-mono",
    ];

    [Theory]
    [InlineData(ThemeKind.Light)]
    [InlineData(ThemeKind.Dark)]
    [InlineData(ThemeKind.HighContrast)]
    public void EveryKindDefinesAll24Variables(ThemeKind kind)
    {
        ThemeMessage t = ThemeMapper.Build(kind, "#0078D4");
        Assert.Equal(Expected, t.Vars.Keys.ToArray());
        Assert.All(t.Vars.Values, v => Assert.False(string.IsNullOrWhiteSpace(v)));
    }

    [Fact]
    public void KindNamesMatchTheProtocol()
    {
        Assert.Equal("light", ThemeMapper.Build(ThemeKind.Light, "#0078D4").KindName);
        Assert.Equal("dark", ThemeMapper.Build(ThemeKind.Dark, "#0078D4").KindName);
        Assert.Equal("highContrast", ThemeMapper.Build(ThemeKind.HighContrast, "#0078D4").KindName);
    }

    [Fact]
    public void LightAndDarkDiffer()
    {
        ThemeMessage light = ThemeMapper.Build(ThemeKind.Light, "#0078D4");
        ThemeMessage dark = ThemeMapper.Build(ThemeKind.Dark, "#0078D4");
        Assert.NotEqual(light.Vars["--installo-bg"], dark.Vars["--installo-bg"]);
        Assert.True(ThemeMapper.Luminance(light.Vars["--installo-bg"]) > ThemeMapper.Luminance(dark.Vars["--installo-bg"]));
        Assert.True(ThemeMapper.Luminance(dark.Vars["--installo-fg"]) > ThemeMapper.Luminance(dark.Vars["--installo-bg"]));
    }

    [Fact]
    public void AccentComesFromWindows()
    {
        ThemeMessage t = ThemeMapper.Build(ThemeKind.Light, "#C239B3");
        Assert.Equal("#C239B3", t.Vars["--installo-accent"]);
        Assert.NotEqual("#C239B3", t.Vars["--installo-accent-hover"]);
    }

    [Theory]
    [InlineData("#FFFF00", "#000000")]
    [InlineData("#005FB8", "#FFFFFF")]
    public void AccentForegroundContrastsWithTheAccent(string accent, string expected) =>
        Assert.Equal(expected, ThemeMapper.Build(ThemeKind.Light, accent).Vars["--installo-accent-fg"]);

    [Fact]
    public void HighContrastUsesTheSystemColors()
    {
        var hc = new HighContrastColors("#000000", "#FFFFFF", "#3FF23F", "#1AEBFF", "#000000", "#FFFF00", "#202020");
        ThemeMessage t = ThemeMapper.Build(ThemeKind.HighContrast, "#0078D4", hc);
        Assert.Equal("#000000", t.Vars["--installo-bg"]);
        Assert.Equal("#FFFFFF", t.Vars["--installo-fg"]);
        Assert.Equal("#1AEBFF", t.Vars["--installo-accent"]);
        Assert.Equal("#000000", t.Vars["--installo-accent-fg"]);
        Assert.Equal("#FFFF00", t.Vars["--installo-link"]);
        Assert.Equal("#3FF23F", t.Vars["--installo-muted"]);
        Assert.Equal("#202020", t.Vars["--installo-bg-raised"]);
        Assert.Equal("#1AEBFF", t.Vars["--installo-focus"]);
    }

    [Fact]
    public void Mix_InterpolatesChannels()
    {
        Assert.Equal("#808080", ThemeMapper.Mix("#000000", "#FFFFFF", 0.5));
        Assert.Equal("#FF0000", ThemeMapper.Mix("#FF0000", "#00FF00", 0));
    }

    [Fact]
    public void ToCss_DeclaresTheVariablesOnRoot()
    {
        string css = ThemeMapper.Build(ThemeKind.Dark, "#0078D4").ToCss();
        Assert.StartsWith(":root {", css);
        Assert.Contains("--installo-bg: #1F1F1F;", css);
    }
}
