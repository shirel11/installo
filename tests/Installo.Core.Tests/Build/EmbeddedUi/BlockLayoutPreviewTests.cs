using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Installo.Core.Build.EmbeddedUi;

namespace Installo.Core.Tests.Build.EmbeddedUi;

/// <summary>A theory that is reported as skipped when the developer preview DLL (build-native.ps1) is missing.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PreviewDllTheoryAttribute : TheoryAttribute
{
    public PreviewDllTheoryAttribute()
    {
        if (BlockLayoutPreviewTests.PreviewDll() is null)
        {
            Skip = "The preview DLL (x64) is not built. Run src/Native/EmbeddedUi/build-native.ps1 first.";
        }
    }
}

/// <summary>
/// The layout rule of docs/ui-blocks.md ("One vertical flow"): whatever block is added to a standard screen, at any place, nothing overlaps.
/// The native preview (<c>layout=</c>) writes the rectangles of the flow and of the real child windows; this checks them for the cases
/// of the owner's report (a checkbox next to the built-in lines of the welcome screen) and for the other screens, in English and Hebrew.
/// </summary>
public sealed class BlockLayoutPreviewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-layout-preview-" + Guid.NewGuid().ToString("N"));

    public BlockLayoutPreviewTests() => Directory.CreateDirectory(_dir);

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

    internal static FileInfo? PreviewDll()
    {
        var dll = EmbeddedUiLocator.FindDll("x64", preview: true);
        return dll is not null && Encoding.Latin1.GetString(File.ReadAllBytes(dll.FullName)).Contains("PreviewEmbeddedUIW", StringComparison.Ordinal) ? dll : null;
    }

    private static object Part(string name) => new { kind = "part", part = name };

    private static object Text(string text, string? style = null) => style is null ? new { kind = "text", text } : new { kind = "text", text, style };

    private static object Field(string id, string label, string type = "text", string[]? options = null, string? hint = null, bool required = false) =>
        new { kind = "field", field = new { id, label, type, options, hint, required = required ? (bool?)true : null } };

    private static object Link(string text) => new { kind = "link", text, url = "https://example.com/help" };

    // name, preview page, screen, blocks
    public static TheoryData<string, string, string, object[]> Cases => new()
    {
        { "welcome-after-hint", "welcome", "welcome", [Part("logo"), Part("title"), Part("subtitle"), Part("hint"), Field("NEWF", "New field", "checkbox")] },
        { "welcome-implicit-hero", "welcome", "welcome", [Part("upgradeNotice"), Field("NEWF", "New field", "checkbox")] },
        { "welcome-between-title-and-subtitle", "welcome", "welcome", [Part("logo"), Part("title"), Field("NEWF", "New field", "checkbox"), Part("subtitle"), Part("hint")] },
        { "welcome-top", "welcome", "welcome", [Field("NEWF", "New field", "checkbox"), Part("logo"), Part("title"), Part("subtitle"), Part("hint")] },
        { "welcome-many", "welcome", "welcome", [Text("First added text"), Field("A_IN", "An input", hint: "A hint"), Field("A_CB", "A checkbox", "checkbox"), Link("A link"), Text("Last added text")] },
        { "ready-text", "ready", "ready", [Part("summary"), Text("An added text under the summary that is long enough to wrap onto a second line in the window.")] },
        { "ready-mixed", "ready", "ready", [Text("On top"), Part("summary"), Field("R_IN", "Input", required: true), Field("R_CB", "Checkbox", "checkbox"), Field("R_CH", "Choice", "choice", ["One", "Two"])] },
        { "folder-input-after", "folder", "folder", [Part("folderPicker"), Field("F_IN", "Extra input", hint: "A hint")] },
        { "folder-input-before", "folder", "folder", [Field("F_IN", "Extra input"), Part("folderPicker"), Field("F_CB", "Option", "checkbox")] },
        { "finish-checkbox", "ok", "finish", [Part("resultMessage"), Part("launchApp"), Field("F_CB", "Open the release notes", "checkbox")] },
        { "finish-input-first", "ok", "finish", [Field("F_IN", "Your e-mail", "email"), Part("launchApp"), Text("Thank you", "note")] },
        { "fail-checkbox", "fail", "fail", [Part("errorDetails"), Field("F_CB", "Send a report", "checkbox")] },
        { "cancel-input", "cancel", "cancel", [Text("Tell us why"), Field("C_IN", "Reason"), Field("C_CB", "Contact me", "checkbox")] },
        { "maint-checkbox", "maint", "maint", [Part("maintenanceOptions"), Field("M_CB", "Keep my settings", "checkbox"), Text("A note", "note")] },
        { "progress-display-only", "progress", "progress", [Text("Added note"), Part("progressStatus"), Part("progressBar"), Link("Read about this release")] },
    };

    private sealed record Rect(double X, double Y, double W, double H, string Name)
    {
        public double Right => X + W;

        public double Bottom => Y + H;

        public bool Overlaps(Rect o) => X < o.Right - 0.5 && o.X < Right - 0.5 && Y < o.Bottom - 0.5 && o.Y < Bottom - 0.5;

        public override string ToString() => $"{Name} [{X:0.#},{Y:0.#} {W:0.#}x{H:0.#}]";
    }

    private JsonDocument Render(string name, string page, string screen, object[] blocks, string language, out string png, object? launch = null)
    {
        var pages = Path.Combine(_dir, name + ".json");
        File.WriteAllText(pages, JsonSerializer.Serialize(new { version = 2, pages = Array.Empty<object>(), screens = new Dictionary<string, object> { [screen] = new { blocks } }, launch },
            new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }), new UTF8Encoding(false));
        png = Path.Combine(_dir, $"{name}-{language}.png");
        var layout = Path.Combine(_dir, $"{name}-{language}.layout.json");
        var config = Path.Combine(_dir, $"{name}-{language}.cfg");
        File.WriteAllLines(config,
            ["page=" + page, "lang=" + language, "product=Contoso 3-Axis Mill Controller", "pages=" + pages, "shot=" + png, "layout=" + layout, "launch=bin\\Mill.exe", "dark=0", "scale=1"],
            new UTF8Encoding(false));
        var rundll = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "rundll32.exe");
        using var process = Process.Start(new ProcessStartInfo(rundll, $"\"{PreviewDll()!.FullName}\",PreviewEmbeddedUI config={config}") { UseShellExecute = false })!;
        if (!process.WaitForExit(60_000))
        {
            process.Kill(true);
            throw new TimeoutException("The native preview did not finish.");
        }

        Assert.True(File.Exists(png), "The preview wrote no picture.");
        Assert.True(File.Exists(layout), "The preview wrote no layout file.");
        return JsonDocument.Parse(File.ReadAllText(layout));
    }

    private static Rect ToRect(JsonElement e, string name) =>
        new(e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble(), e.GetProperty("w").GetDouble(), e.GetProperty("h").GetDouble(), name);

    [PreviewDllTheory]
    [MemberData(nameof(Cases))]
    public void NothingOverlaps_InEnglishAndHebrew(string name, string page, string screen, object[] blocks)
    {
        foreach (var language in new[] { "en", "he" })
        {
            using var doc = Render(name, page, screen, blocks, language, out _);
            var root = doc.RootElement;
            var host = root.GetProperty("hostRect").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            var placed = root.GetProperty("placed").EnumerateArray()
                .Select(p => (Kind: p.GetProperty("kind").GetString()!, Rect: ToRect(p, p.GetProperty("kind").GetString() + (p.TryGetProperty("part", out var part) ? ":" + part.GetString() : ""))))
                .ToList();
            var leaves = placed.Where(p => p.Kind is not ("group" or "columns")).Select(p => p.Rect).ToList();
            var controls = root.GetProperty("controls").EnumerateArray().Select(c => ToRect(c, "control '" + c.GetProperty("text").GetString() + "'")).ToList();

            // 1. no two blocks of the flow, and no two real controls, intersect
            for (var i = 0; i < leaves.Count; i++)
            {
                for (var j = i + 1; j < leaves.Count; j++)
                {
                    Assert.False(leaves[i].Overlaps(leaves[j]), $"{name} {language}: {leaves[i]} overlaps {leaves[j]}");
                }
            }

            for (var i = 0; i < controls.Count; i++)
            {
                for (var j = i + 1; j < controls.Count; j++)
                {
                    Assert.False(controls[i].Overlaps(controls[j]), $"{name} {language}: {controls[i]} overlaps {controls[j]}");
                }
            }

            // 2. the flow starts below the title and the subtitle of the screen, and the controls stay inside the host
            Assert.True(leaves.Count > 0, $"{name} {language}: nothing was placed");
            Assert.True(leaves.Min(r => r.Y) >= root.GetProperty("headerBottom").GetDouble() - 0.5, $"{name} {language}: the flow starts inside the header");
            foreach (var c in controls)
            {
                Assert.True(c.X >= host[0] - 0.5 && c.Right <= host[0] + host[2] + 0.5, $"{name} {language}: {c} is outside the host");
            }

            // 3. blocks are 8 DIPs apart (the flow is one column; a block that carries its own trailing space, like the hero parts, is further apart)
            var ordered = leaves.OrderBy(r => r.Y).ToList();
            for (var i = 1; i < ordered.Count; i++)
            {
                Assert.True(ordered[i].Y - ordered[i - 1].Bottom >= 7.5, $"{name} {language}: {ordered[i - 1]} and {ordered[i]} are closer than 8");
            }

            // 4. when everything fits (no scroll bar) the flow ends inside the host; right to left: every control ends at the right edge of the content
            var fits = root.GetProperty("contentH").GetDouble() <= host[3] + 0.5;
            if (fits)
            {
                Assert.True(leaves.Max(r => r.Bottom) <= host[1] + host[3] + 0.5, $"{name} {language}: the flow leaves the host");
                // an edit box sits 6 or 10 inside its frame; everything else is flush with the edge of the content: left in English, right in Hebrew
                var rtl = root.GetProperty("rtl").GetBoolean();
                foreach (var c in controls.Where(c => c.W > 100))
                {
                    var inset = rtl ? host[0] + host[2] - 4 - c.Right : c.X - (host[0] + 4);
                    Assert.True(new[] { 0.0, 6.0, 10.0 }.Any(i => Math.Abs(inset - i) < 1.5), $"{name} {language}: {c} is {inset:0.#} from the start edge of the content");
                }
            }
        }
    }

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void AnInputAtTheTopOfTheWelcomeScreen_StaysOutOfTheGlassBand(string language)
    {
        // GDI controls turn see-through on the glass header band (the top 96 DIPs), so the flow moves down instead.
        using var doc = Render("glass", "welcome", "welcome", [Field("NEWF", "New field", "checkbox"), Part("logo")], language, out _);
        var control = Assert.Single(doc.RootElement.GetProperty("controls").EnumerateArray());
        Assert.True(control.GetProperty("y").GetDouble() >= 96.0, "the checkbox sits in the glass band");
    }

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void AddingABlock_DoesNotMoveTheBuiltInPartsAbove(string language)
    {
        // "Adding an element must not change how the existing content looks": the hero of the welcome screen is at the same places with and without the added checkbox.
        using var without = Render("hero-a", "welcome", "welcome", [Part("logo"), Part("title"), Part("subtitle"), Part("hint")], language, out _);
        using var with = Render("hero-b", "welcome", "welcome", [Part("logo"), Part("title"), Part("subtitle"), Part("hint"), Field("NEWF", "New field", "checkbox")], language, out _);
        var a = without.RootElement.GetProperty("placed").EnumerateArray().Select(p => ToRect(p, "p")).ToList();
        var b = with.RootElement.GetProperty("placed").EnumerateArray().Take(4).Select(p => ToRect(p, "p")).ToList();
        Assert.Equal(a, b);
        // and the implicit hero (a list without hero parts) is the same four rectangles
        using var implicitHero = Render("hero-c", "welcome", "welcome", [Part("upgradeNotice")], language, out _);
        Assert.Equal(a, implicitHero.RootElement.GetProperty("placed").EnumerateArray().Select(p => ToRect(p, "p")).ToList());
    }

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void ACheckboxWithNothingToSayUnderIt_TakesNoMessageLine(string language)
    {
        using var doc = Render("spacing", "ready", "ready", [Field("A", "One", "checkbox"), Field("B", "Two", "checkbox"), Field("C", "Three", "text", required: true)], language, out _);
        var rects = doc.RootElement.GetProperty("placed").EnumerateArray().Select(p => ToRect(p, "p")).ToList();
        Assert.Equal(28.0, rects[0].H);
        Assert.Equal(rects[0].Bottom + 8.0, rects[1].Y, 0.5);
        Assert.Equal(20.0 + 32.0 + 2.0 + 16.0, rects[2].H); // an input that can show a message keeps its line
    }

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void LaunchCheckbox_StartsTickedByDefault_AndCanStartUntickedWithItsOwnText(string language)
    {
        // the default layout of the finish screen (the result message and the launch checkbox) with and without ui.launchAfterInstall { checked: false, text }
        object[] blocks = [Part("resultMessage"), Part("launchApp")];
        using var plain = Render("launch-default", "ok", "finish", blocks, language, out _);
        var box = Assert.Single(plain.RootElement.GetProperty("controls").EnumerateArray());
        Assert.True(box.GetProperty("checked").GetBoolean());

        using var unticked = Render("launch-unticked", "ok", "finish", blocks, language, out _, new { present = true, @checked = false, text = "Open Mill now" });
        box = Assert.Single(unticked.RootElement.GetProperty("controls").EnumerateArray());
        Assert.False(box.GetProperty("checked").GetBoolean());
        Assert.Equal("Open Mill now", box.GetProperty("text").GetString()!.Trim((char)0x202A, (char)0x202C));
    }

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void LaunchCheckbox_WithAConditionThatDoesNotHold_IsNotOffered(string language)
    {
        using var doc = Render("launch-when", "ok", "finish", [Part("resultMessage"), Part("launchApp")], language, out _, new { when = "NEVER_SET = \"1\"" });
        Assert.Empty(doc.RootElement.GetProperty("controls").EnumerateArray());
    }

    [PreviewDllTheory]
    [InlineData("en")]
    [InlineData("he")]
    public void LaunchCheckbox_ConditionCanReadAnInputOfTheFinishScreen(string language)
    {
        // a checkbox ticked on the finish screen decides whether the launch checkbox is offered: here it is ticked by default, so both show
        using var doc = Render("launch-input", "ok", "finish",
            [Part("launchApp"), new { kind = "field", field = new { id = "OPEN_NOW", label = "Open it", type = "checkbox", @default = "1" } }], language, out _, new { when = "OPEN_NOW = \"1\"" });
        Assert.Equal(2, doc.RootElement.GetProperty("controls").GetArrayLength());
    }
}
