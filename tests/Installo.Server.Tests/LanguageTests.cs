using System.Text.Json;
using Installo.Server.Language;

namespace Installo.Server.Tests;

public sealed class LanguageTests : IDisposable
{
    private const string Uri = "file:///C:/proj/installo.yaml";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-srv-lang-" + Guid.NewGuid().ToString("N"));

    public LanguageTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private const string Header = """
        schemaVersion: 1
        product:
          name: Demo
          manufacturer: Test Co
          version: 1.0.0
          upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F60
        files:
          - source: ./payload
        """;

    private static JsonElement Ranges(JsonElement diagnostic, string name) => diagnostic.GetProperty("range").GetProperty(name);

    [Fact]
    public async Task Invalid_yaml_publishes_diagnostics_with_code_href_and_lsp_range()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = "schemaVersion: 1\nproduct:\n  name: Demo\n  manufacturer: Test\n  version: 1.0.0\n  upgradeCode: not-a-guid\nfiles:\n  - source: ./x\n";
        await client.OpenAsync(Uri, text);

        var published = await client.WaitForDiagnosticsAsync(Uri, p => p.GetProperty("diagnostics").GetArrayLength() > 0);
        var diagnostic = published.GetProperty("diagnostics").EnumerateArray().First(d => d.GetProperty("code").GetString() == "INS1006");
        Assert.Equal(1, diagnostic.GetProperty("severity").GetInt32());
        Assert.Equal("installo", diagnostic.GetProperty("source").GetString());
        Assert.EndsWith("docs/diagnostics.md#ins1006", diagnostic.GetProperty("codeDescription").GetProperty("href").GetString());

        // The error is on the value of line 6 (zero-based 5): "  upgradeCode: not-a-guid".
        var line = text.Split('\n')[5];
        Assert.Equal(5, Ranges(diagnostic, "start").GetProperty("line").GetInt32());
        Assert.Equal(line.IndexOf("not-a-guid", StringComparison.Ordinal), Ranges(diagnostic, "start").GetProperty("character").GetInt32());
        Assert.Equal(line.Length, Ranges(diagnostic, "end").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Columns_after_hebrew_text_are_utf16_code_units()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var line = "product: { name: שלום עולם, bogusKey: 1 }";
        var text = "schemaVersion: 1\n" + line + "\nfiles:\n  - source: ./x\n";
        await client.OpenAsync(Uri, text);

        var published = await client.WaitForDiagnosticsAsync(Uri, p => p.GetProperty("diagnostics").EnumerateArray().Any(d => d.GetProperty("code").GetString() == "INS1002"));
        var unknown = published.GetProperty("diagnostics").EnumerateArray().First(d => d.GetProperty("code").GetString() == "INS1002");
        Assert.Equal(1, Ranges(unknown, "start").GetProperty("line").GetInt32());
        Assert.Equal(line.IndexOf("bogusKey", StringComparison.Ordinal), Ranges(unknown, "start").GetProperty("character").GetInt32());
        Assert.Equal(line.IndexOf("bogusKey", StringComparison.Ordinal) + "bogusKey".Length, Ranges(unknown, "end").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Columns_after_an_emoji_count_two_code_units()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var line = "product: { name: \"\U0001F600 smile\", bogusKey: 1 }";
        await client.OpenAsync(Uri, "schemaVersion: 1\n" + line + "\nfiles:\n  - source: ./x\n");

        var published = await client.WaitForDiagnosticsAsync(Uri, p => p.GetProperty("diagnostics").EnumerateArray().Any(d => d.GetProperty("code").GetString() == "INS1002"));
        var unknown = published.GetProperty("diagnostics").EnumerateArray().First(d => d.GetProperty("code").GetString() == "INS1002");
        Assert.Equal(line.IndexOf("bogusKey", StringComparison.Ordinal), Ranges(unknown, "start").GetProperty("character").GetInt32());
    }

    [Fact]
    public async Task Changes_are_debounced_and_the_last_text_wins()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        await client.OpenAsync(Uri, "product: [\n");
        for (var i = 2; i < 8; i++)
        {
            await client.ChangeAsync(Uri, "product: [" + new string('x', i) + "\n", i);
        }

        await client.ChangeAsync(Uri, Header + "\n", 20);
        var final = await client.WaitForDiagnosticsAsync(Uri, p => p.GetProperty("version").GetInt32() == 20);
        Assert.DoesNotContain(final.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("severity").GetInt32() == 1 && d.GetProperty("code").GetString()!.StartsWith("INS1", StringComparison.Ordinal));

        // Edits that arrived within the debounce window never produce their own publication.
        var versions = client.Notifications("textDocument/publishDiagnostics").Select(p => p.GetProperty("version").GetInt32()).ToList();
        Assert.True(versions.Count < 9, "Expected fewer publications than edits, got " + string.Join(",", versions));
    }

    [Fact]
    public async Task Closing_a_document_clears_its_diagnostics()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        await client.OpenAsync(Uri, "product: [\n");
        await client.WaitForDiagnosticsAsync(Uri, p => p.GetProperty("diagnostics").GetArrayLength() > 0);
        await client.NotifyAsync("textDocument/didClose", $$$"""{"textDocument":{"uri":"{{{Uri}}}"}}""");
        await client.WaitForDiagnosticsAsync(Uri, p => p.GetProperty("diagnostics").GetArrayLength() == 0 && !p.TryGetProperty("version", out _));
    }

    [Fact]
    public async Task Hover_on_upgradeCode_returns_the_schema_description()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        await client.OpenAsync(Uri, Header + "\n");
        var line = Header.Split('\n').ToList().FindIndex(l => l.Contains("upgradeCode"));

        var hover = TestClient.Result(await client.RequestAsync("textDocument/hover", Position(line, 6)));
        var markdown = hover.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("Stable GUID that identifies this product family", markdown);
        Assert.Contains("product.upgradeCode", markdown);
        Assert.Equal(line, hover.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());

        // Nowhere in particular: no hover.
        Assert.Equal(JsonValueKind.Null, TestClient.Result(await client.RequestAsync("textDocument/hover", Position(0, 40))).ValueKind);
    }

    [Fact]
    public async Task Hover_on_an_enum_value_shows_the_allowed_values()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = Header + "\nservices:\n  - name: Svc\n    executable: a.exe\n    start: delayedAuto\n";
        await client.OpenAsync(Uri, text);
        var lines = text.Split('\n');
        var line = Array.FindIndex(lines, l => l.Contains("start:"));

        var hover = TestClient.Result(await client.RequestAsync("textDocument/hover", Position(line, lines[line].IndexOf("delayed", StringComparison.Ordinal) + 2)));
        var markdown = hover.GetProperty("contents").GetProperty("value").GetString()!;
        Assert.Contains("Value `delayedAuto`", markdown);
        Assert.Contains("services.start", markdown);
        Assert.Contains("`auto`", markdown);
    }

    [Fact]
    public async Task Completion_inside_a_service_item_offers_the_missing_keys()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = Header + "\nservices:\n  - name: Svc\n    executable: a.exe\n    \n";
        await client.OpenAsync(Uri, text);
        var lines = text.Split('\n');
        var line = lines.Length - 2;

        var labels = Labels(await client.RequestAsync("textDocument/completion", Position(line, 4)));
        Assert.Contains("account", labels);
        Assert.Contains("start", labels);
        Assert.Contains("dependencies", labels);
        Assert.DoesNotContain("name", labels);
        Assert.DoesNotContain("executable", labels);
    }

    [Fact]
    public async Task Completion_after_a_dash_offers_the_keys_of_a_new_item()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = Header + "\nservices:\n  - \n";
        await client.OpenAsync(Uri, text);
        var line = text.Split('\n').Length - 2;

        var labels = Labels(await client.RequestAsync("textDocument/completion", Position(line, 4)));
        Assert.Contains("name", labels);
        Assert.Contains("account", labels);
    }

    [Fact]
    public async Task Completion_at_the_top_level_offers_root_keys_that_are_missing()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = Header + "\n\n";
        await client.OpenAsync(Uri, text);
        var line = text.Split('\n').Length - 2;

        var labels = Labels(await client.RequestAsync("textDocument/completion", Position(line, 0)));
        Assert.Contains("services", labels);
        Assert.Contains("shortcuts", labels);
        Assert.DoesNotContain("product", labels);
        Assert.DoesNotContain("files", labels);
    }

    [Fact]
    public async Task Completion_of_an_enum_value_lists_the_allowed_values()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = Header + "\nservices:\n  - name: Svc\n    executable: a.exe\n    start: \n";
        await client.OpenAsync(Uri, text);
        var lines = text.Split('\n');
        var line = Array.FindIndex(lines, l => l.Contains("start:"));

        var labels = Labels(await client.RequestAsync("textDocument/completion", Position(line, lines[line].Length)));
        Assert.Equal(["auto", "delayedAuto", "manual", "disabled"], labels);
    }

    [Fact]
    public async Task Completion_offers_feature_ids_and_files_relative_to_the_yaml_folder()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "payload", "bin"));
        File.WriteAllText(Path.Combine(_dir, "payload", "app.exe"), "x");
        File.WriteAllText(Path.Combine(_dir, "readme.txt"), "x");
        var uri = new System.Uri(Path.Combine(_dir, "installo.yaml")).AbsoluteUri;

        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = "features:\n  - id: Core\n  - id: Tools\nfiles:\n  - source: payload/\n    feature: \n";
        await client.OpenAsync(uri, text);
        var lines = text.Split('\n');

        var featureLine = Array.FindIndex(lines, l => l.TrimStart().StartsWith("feature:", StringComparison.Ordinal));
        var features = Labels(await client.RequestAsync("textDocument/completion", Position(featureLine, lines[featureLine].Length, uri)));
        Assert.Equal(["Core", "Tools"], features);

        var sourceLine = Array.FindIndex(lines, l => l.Contains("source:"));
        var paths = Labels(await client.RequestAsync("textDocument/completion", Position(sourceLine, lines[sourceLine].Length, uri)));
        Assert.Equal(["bin/", "app.exe"], paths);

        await client.ChangeAsync(uri, text.Replace("source: payload/", "source: "), 2);
        var roots = Labels(await client.RequestAsync("textDocument/completion", Position(sourceLine, "  - source: ".Length, uri)));
        Assert.Contains("payload/", roots);
        Assert.Contains("readme.txt", roots);
    }

    [Fact]
    public async Task Document_symbols_give_an_outline_of_the_sections()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        var text = Header + "\nservices:\n  - name: Alpha\n    executable: a.exe\n  - name: Beta\n    executable: b.exe\nfeatures:\n  - id: Core\n";
        await client.OpenAsync(Uri, text);

        var symbols = TestClient.Result(await client.RequestAsync("textDocument/documentSymbol", $$$"""{"textDocument":{"uri":"{{{Uri}}}"}}""")).EnumerateArray().ToList();
        Assert.Equal(["schemaVersion", "product", "files", "services", "features"], symbols.Select(s => s.GetProperty("name").GetString()!).ToArray());

        var product = symbols.First(s => s.GetProperty("name").GetString() == "product");
        Assert.Equal(["name", "manufacturer", "version", "upgradeCode"], product.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).ToArray());

        var services = symbols.First(s => s.GetProperty("name").GetString() == "services");
        Assert.Equal(["Alpha", "Beta"], services.GetProperty("children").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).ToArray());
        var alpha = services.GetProperty("children")[0];
        Assert.True(alpha.GetProperty("range").GetProperty("end").GetProperty("line").GetInt32() > alpha.GetProperty("range").GetProperty("start").GetProperty("line").GetInt32());
        var files = symbols.First(s => s.GetProperty("name").GetString() == "files");
        Assert.Equal("./payload", files.GetProperty("children")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void Text_document_maps_positions_in_utf16_code_units_and_all_line_endings()
    {
        var doc = new TextDocument("a\r\nשלום\n\U0001F600x\rend");
        Assert.Equal(4, doc.LineCount);
        Assert.Equal("שלום", doc.Line(1));
        Assert.Equal("\U0001F600x", doc.Line(2));
        Assert.Equal(3, doc.PositionAt(doc.OffsetAt(new TextPosition(2, 3))).Character);
        Assert.Equal(new TextPosition(3, 1), doc.PositionAt(doc.Text.Length - 2));
        // Positions past the end of a line clamp to the line end, as LSP requires.
        Assert.Equal(doc.OffsetAt(new TextPosition(1, 4)), doc.OffsetAt(new TextPosition(1, 99)));
    }

    [Fact]
    public void Incremental_changes_apply_to_the_right_offsets()
    {
        var doc = new TextDocument("one\ntwo\nthree");
        var changed = doc.Apply([(new TextRange(new TextPosition(1, 0), new TextPosition(1, 3)), "2")], 2);
        Assert.Equal("one\n2\nthree", changed.Text);
        Assert.Equal(2, changed.Version);
    }

    private static string Position(int line, int character, string uri = Uri) =>
        $$$"""{"textDocument":{"uri":{{{JsonSerializer.Serialize(uri)}}}},"position":{"line":{{{line}}},"character":{{{character}}}}}""";

    private static string[] Labels(JsonElement response) =>
        TestClient.Result(response).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("label").GetString()!).ToArray();
}
