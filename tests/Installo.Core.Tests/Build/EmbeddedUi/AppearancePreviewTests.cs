using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Installo.Core.Tests.Build.EmbeddedUi;

/// <summary>
/// The new blocks (button, divider, callout, list, multiline field) and the appearance of a block (pages.json version 4), drawn by the native
/// preview: nothing overlaps in English and Hebrew, in the light and in the dark theme, and a styled text really looks different.
/// Set <c>INSTALLO_APPEARANCE_PREVIEWS</c> to a folder to keep the rendered pictures there.
/// </summary>
public sealed class AppearancePreviewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-appearance-preview-" + Guid.NewGuid().ToString("N"));

    public AppearancePreviewTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private static object Part(string name) => new { kind = "part", part = name };

    private sealed record Rect(double X, double Y, double W, double H, string Name)
    {
        public double Right => X + W;

        public double Bottom => Y + H;

        public bool Overlaps(Rect o) => X < o.Right - 0.5 && o.X < Right - 0.5 && Y < o.Bottom - 0.5 && o.Y < Bottom - 0.5;

        public bool Contains(Rect o) => o.X >= X - 0.5 && o.Y >= Y - 0.5 && o.Right <= Right + 0.5 && o.Bottom <= Bottom + 0.5;

        public override string ToString() => $"{Name} [{X:0.#},{Y:0.#} {W:0.#}x{H:0.#}]";
    }

    private JsonDocument Render(string name, string page, string screen, object[] blocks, string language, bool dark, out string png)
    {
        var pages = Path.Combine(_dir, name + ".json");
        File.WriteAllText(pages, JsonSerializer.Serialize(new { version = 4, pages = Array.Empty<object>(), screens = new Dictionary<string, object> { [screen] = new { blocks } } },
            new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }), new UTF8Encoding(false));
        var stem = $"{name}-{language}-{(dark ? "dark" : "light")}";
        png = Path.Combine(_dir, stem + ".png");
        var layout = Path.Combine(_dir, stem + ".layout.json");
        var config = Path.Combine(_dir, stem + ".cfg");
        File.WriteAllLines(config,
            ["page=" + page, "lang=" + language, "product=Contoso 3-Axis Mill Controller", "pages=" + pages, "shot=" + png, "layout=" + layout, "launch=bin\\Mill.exe", "dark=" + (dark ? "1" : "0"), "scale=1"],
            new UTF8Encoding(false));
        var rundll = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "rundll32.exe");
        using var process = Process.Start(new ProcessStartInfo(rundll, $"\"{BlockLayoutPreviewTests.PreviewDll()!.FullName}\",PreviewEmbeddedUI config={config}") { UseShellExecute = false })!;
        if (!process.WaitForExit(60_000))
        {
            process.Kill(true);
            throw new TimeoutException("The native preview did not finish.");
        }

        Assert.True(File.Exists(png), "The preview wrote no picture.");
        Assert.True(File.Exists(layout), "The preview wrote no layout file.");
        var keep = Environment.GetEnvironmentVariable("INSTALLO_APPEARANCE_PREVIEWS");
        if (!string.IsNullOrWhiteSpace(keep))
        {
            Directory.CreateDirectory(keep);
            File.Copy(png, Path.Combine(keep, stem + ".png"), true);
        }

        return JsonDocument.Parse(File.ReadAllText(layout));
    }

    private static Rect ToRect(JsonElement e, string name) =>
        new(e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble(), e.GetProperty("w").GetDouble(), e.GetProperty("h").GetDouble(), name);

    /// <summary>The box (background and border included) of a placed block.</summary>
    private static Rect ToBox(JsonElement p)
    {
        var b = p.GetProperty("box").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        return new Rect(b[0], b[1], b[2], b[3], p.GetProperty("kind").GetString() + (p.TryGetProperty("part", out var part) ? ":" + part.GetString() : ""));
    }

    private static (List<(string Kind, Rect Box, Rect Content)> Placed, List<Rect> Controls, double[] Host) Read(JsonDocument doc)
    {
        var root = doc.RootElement;
        var placed = root.GetProperty("placed").EnumerateArray().Select(p => (p.GetProperty("kind").GetString()!, ToBox(p), ToRect(p, p.GetProperty("kind").GetString()!))).ToList();
        var controls = root.GetProperty("controls").EnumerateArray().Select(c => ToRect(c, "control '" + c.GetProperty("text").GetString() + "'")).ToList();
        return (placed, controls, root.GetProperty("hostRect").EnumerateArray().Select(v => v.GetDouble()).ToArray());
    }

    /// <summary>No two blocks of the flow (and no two controls) intersect, and consecutive blocks keep at least 8 DIPs between their boxes.</summary>
    private static void AssertFlow(string label, JsonDocument doc)
    {
        var (placed, controls, host) = Read(doc);
        var leaves = placed.Where(p => p.Kind is not ("group" or "columns")).Select(p => p.Box).ToList();
        Assert.NotEmpty(leaves);
        for (var i = 0; i < leaves.Count; i++)
        {
            for (var j = i + 1; j < leaves.Count; j++)
            {
                Assert.False(leaves[i].Overlaps(leaves[j]), $"{label}: {leaves[i]} overlaps {leaves[j]}");
            }
        }

        for (var i = 0; i < controls.Count; i++)
        {
            for (var j = i + 1; j < controls.Count; j++)
            {
                Assert.False(controls[i].Overlaps(controls[j]), $"{label}: {controls[i]} overlaps {controls[j]}");
            }

            Assert.True(controls[i].X >= host[0] - 0.5 && controls[i].Right <= host[0] + host[2] + 0.5, $"{label}: {controls[i]} is outside the host");
        }

        var ordered = leaves.OrderBy(r => r.Y).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            Assert.True(ordered[i].Y - ordered[i - 1].Bottom >= 7.5, $"{label}: {ordered[i - 1]} and {ordered[i]} are closer than 8");
        }

        // everything a block draws stays inside its box: the content of a block is inside its box, and the children of a group inside the frame
        foreach (var (kind, box, content) in placed)
        {
            if (kind is not ("group" or "columns"))
            {
                Assert.True(box.Contains(content), $"{label}: the content {content} of a {kind} is outside its box {box}");
            }
        }

    }

    private static object Callout(string text, string? title = null, string? tone = null, object? appearance = null) => new { kind = "callout", text, title, tone, appearance };

    private static object[] WelcomeEn =>
    [
        Part("title"),
        Callout("Close any running Mill session before you continue.", "Before you start", "warning"),
        new { kind = "list", items = new[] { "Axis calibration is kept", "Tool offsets are kept", "A new profile is created" }, marker = "check" },
        new { kind = "divider" },
        new { kind = "button", id = "release-notes", text = "Release notes", style = "primary" },
    ];

    private static object[] WelcomeHe =>
    [
        Part("title"),
        Callout("סגור כל הפעלה פעילה של Mill לפני שממשיכים.", "לפני שמתחילים", "warning"),
        new { kind = "list", items = new[] { "כיול הצירים נשמר", "היסטים של כלים נשמרים", "נוצר פרופיל חדש 3-Axis" }, marker = "number" },
        new { kind = "divider" },
        new { kind = "button", id = "release-notes", text = "הערות מהדורה", style = "primary" },
    ];

    [PreviewDllTheory]
    [InlineData("en", false)]
    [InlineData("en", true)]
    [InlineData("he", false)]
    [InlineData("he", true)]
    public void WelcomeWithCalloutListDividerAndButton_NothingOverlaps(string language, bool dark)
    {
        using var doc = Render("welcome", "welcome", "welcome", language == "he" ? WelcomeHe : WelcomeEn, language, dark, out _);
        AssertFlow($"welcome {language} dark={dark}", doc);
        var (placed, controls, _) = Read(doc);
        foreach (var kind in new[] { "callout", "list", "divider", "button" })
        {
            Assert.Contains(placed, p => p.Kind == kind);
        }

        // the divider is a 1 DIP line, the callout is taller than its icon, the button is a real control
        Assert.Equal(1.0, placed.Single(p => p.Kind == "divider").Box.H);
        Assert.True(placed.Single(p => p.Kind == "callout").Box.H >= 20 + 2 * 12 + 1);
        Assert.Contains(controls, c => c.Name.Contains(language == "he" ? "הערות" : "Release"));
    }

    private static object[] Styled(string heading, string body, string group, string inner) =>
    [
        new { kind = "text", text = heading, appearance = new { size = 20, weight = "bold", color = "#C42B1C", align = "center" } },
        new { kind = "text", text = body },
        new
        {
            kind = "group",
            text = group,
            appearance = new { background = "#EEF4FF", border = "accent", borderWidth = 2, radius = 12, padding = 16, spaceBefore = 8 },
            blocks = new object[] { new { kind = "text", text = inner, appearance = new { italic = true, color = "dim" } } },
        },
    ];

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void StyledTextAndGroup_NothingOverlaps_AndTheStyleShows(string language)
    {
        var he = language == "he";
        object[] styled = he
            ? Styled("כותרת גדולה ואדומה", "טקסט רגיל מתחת לכותרת, ארוך מספיק כדי לעבור לשורה שנייה בחלון הזה של ההתקנה.", "קבוצה", "טקסט נטוי בתוך הקבוצה")
            : Styled("A large red heading", "Plain text under the heading, long enough to wrap onto a second line in this installer window.", "Group", "Italic text inside the group");
        using var doc = Render("styled", "ready", "ready", styled, language, false, out var styledPng);
        AssertFlow($"styled {language}", doc);
        var (placed, _, _) = Read(doc);
        // 20 pt is 26.7 DIPs: the heading box is taller than a plain line, and the group has its 16 padding and 2 border on every side
        Assert.True(placed[0].Box.H >= 26, $"the 20 pt heading is {placed[0].Box.H} high");
        var group = placed.Single(p => p.Kind == "group");
        var inner = placed.Last();
        Assert.True(inner.Box.X - group.Box.X >= 18 - 0.5 && group.Box.Right - inner.Box.Right >= 18 - 0.5, "the group keeps its padding and border");

        // the same text without any appearance draws differently
        object[] plain = he
            ? [new { kind = "text", text = "כותרת גדולה ואדומה" }, new { kind = "text", text = "טקסט רגיל מתחת לכותרת, ארוך מספיק כדי לעבור לשורה שנייה בחלון הזה של ההתקנה." }, new { kind = "group", text = "קבוצה", blocks = new object[] { new { kind = "text", text = "טקסט נטוי בתוך הקבוצה" } } }]
            : [new { kind = "text", text = "A large red heading" }, new { kind = "text", text = "Plain text under the heading, long enough to wrap onto a second line in this installer window." }, new { kind = "group", text = "Group", blocks = new object[] { new { kind = "text", text = "Italic text inside the group" } } }];
        using var plainDoc = Render("plain", "ready", "ready", plain, language, false, out var plainPng);
        Assert.NotEqual(File.ReadAllBytes(plainPng), File.ReadAllBytes(styledPng));
        Assert.True(placed[0].Box.H > Read(plainDoc).Placed[0].Box.H, "a larger size makes the block taller");
    }

    [PreviewDllTheory]
    [InlineData("en")]
    public void FinishWithACheckbox_Renders_AndStaysOneFlow(string language)
    {
        object[] blocks = [Part("resultMessage"), Part("launchApp"), new { kind = "field", field = new { id = "F_CB", label = "Open the release notes", type = "checkbox" } }];
        using var doc = Render("finish-checkbox", "ok", "finish", blocks, language, false, out _);
        AssertFlow("finish-checkbox", doc);
    }

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void MultilineField_HeightFollowsRows(string language)
    {
        object[] Blocks(int rows) => [new { kind = "field", field = new { id = "NOTES", label = language == "he" ? "הערות" : "Notes", type = "multiline", rows } }];
        using var two = Render("rows2", "ready", "ready", Blocks(2), language, false, out _);
        using var six = Render("rows6", "ready", "ready", Blocks(6), language, false, out _);
        AssertFlow("rows", six);
        var h2 = Read(two).Placed.Single().Box.H;
        var h6 = Read(six).Placed.Single().Box.H;
        Assert.Equal(20 + 2 * 20 + 16, h2, 0.5);
        Assert.Equal(20 + 6 * 20 + 16, h6, 0.5);
    }
}
