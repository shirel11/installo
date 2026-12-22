using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Parsing;
using Installo.Server.Language;

namespace Installo.Server.Tests;

/// <summary>The server methods that expose the other commands of the command line tool.</summary>
public sealed class ToolMethodTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-srv-tools-" + Guid.NewGuid().ToString("N"));
    private readonly string _envName = "INSTALLO_SRV_TEST_KEY_" + Guid.NewGuid().ToString("N");

    public ToolMethodTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(_envName, null);
        Directory.Delete(_dir, recursive: true);
    }

    private static string Json(string text) => JsonSerializer.Serialize(text);

    private static int ErrorCode(JsonElement response) => response.GetProperty("error").GetProperty("code").GetInt32();

    private static async Task<JsonElement> Call(TestClient client, string method, string parameters) =>
        TestClient.Result(await client.RequestAsync(method, parameters));

    private const string Yaml = """
        schemaVersion: 1
        product:
          name: Tool App
          manufacturer: Test Co
          version: 1.0.0
          upgradeCode: 7A1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F61
        platform: x64
        scope: perMachine
        files:
          - source: ./payload
        """;

    private string WriteProject(string folder, string extra = "", string version = "1.0.0")
    {
        var root = Path.Combine(_dir, folder);
        Directory.CreateDirectory(Path.Combine(root, "payload"));
        File.WriteAllText(Path.Combine(root, "payload", "readme.txt"), "hello " + version);
        var yaml = Path.Combine(root, "installo.yaml");
        File.WriteAllText(yaml, Yaml.Replace("1.0.0", version).Replace("\r\n", "\n") + "\n" + extra);
        return yaml;
    }

    private string BuildMsi(string folder, string version = "1.0.0", string extra = "")
    {
        var yaml = WriteProject(folder, extra, version);
        var project = ProjectParser.ParseFile(yaml).Project!;
        var msi = Path.Combine(_dir, folder, "out.msi");
        var result = MsiBuilder.Build(project, new BuildOptions(msi, Path.Combine(_dir, folder, "obj")));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return msi;
    }

    // ---- templates and init ----------------------------------------------------------------------------------

    [Fact]
    public async Task Templates_lists_blank_first_then_every_template_with_title_and_description()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/templates", "{}");

        var list = result.GetProperty("templates").EnumerateArray().ToList();
        Assert.Equal("blank", list[0].GetProperty("id").GetString());
        Assert.Contains(list, t => t.GetProperty("id").GetString() == "wpf");
        Assert.All(list, t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("title").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("description").GetString()));
        });
    }

    [Theory]
    [InlineData("wpf")]
    [InlineData("service")]
    [InlineData("blank")]
    public async Task Init_returns_yaml_that_parses_without_errors(string template)
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/init", $$"""{"template":"{{template}}","name":"Demo App","manufacturer":"Acme"}""");

        var yaml = result.GetProperty("yaml").GetString()!;
        var parse = ProjectLoader.LoadText(yaml, Path.Combine(_dir, "installo.yaml"));
        Assert.False(parse.HasErrors, string.Join("; ", parse.Diagnostics.Select(d => d.Message)));
        Assert.Equal("Demo App", parse.Project!.Product.Name);
        Assert.Equal(result.GetProperty("upgradeCode").GetString(), parse.Project.Product.UpgradeCode.ToString().ToUpperInvariant());
    }

    [Fact]
    public async Task Init_without_arguments_uses_defaults_and_an_unknown_template_is_refused()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var plain = await Call(client, "installo/init", "{}");
        Assert.Contains("My App", plain.GetProperty("yaml").GetString());

        var bad = await client.RequestAsync("installo/init", """{"template":"nope"}""");
        Assert.Equal(-32602, ErrorCode(bad));
        Assert.Contains("wpf", bad.GetProperty("error").GetProperty("message").GetString());
    }

    // ---- import ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Import_wix_returns_the_yaml_and_report_without_writing_files()
    {
        var wxs = Path.Combine(_dir, "Package.wxs");
        File.WriteAllText(wxs, """
            <Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
              <Package Name="Imp Demo" Manufacturer="Acme" Version="1.0.0" UpgradeCode="3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21">
                <StandardDirectory Id="ProgramFiles64Folder"><Directory Id="INSTALLFOLDER" Name="Demo" /></StandardDirectory>
                <Feature Id="Main" Level="1"><Component Directory="INSTALLFOLDER"><File Source="demo.exe" /></Component></Feature>
              </Package>
            </Wix>
            """);
        File.WriteAllText(Path.Combine(_dir, "demo.exe"), "x");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/import", $$"""{"kind":"wix","path":{{Json(wxs)}}}""");

        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Contains("upgradeCode: 3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21", result.GetProperty("yaml").GetString());
        Assert.False(string.IsNullOrWhiteSpace(result.GetProperty("report").GetString()));
        Assert.Equal(JsonValueKind.Array, result.GetProperty("diagnostics").ValueKind);
        Assert.False(File.Exists(Path.Combine(_dir, "installo.yaml")));
    }

    [Fact]
    public async Task Import_refuses_an_unknown_kind_and_a_missing_input()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/import", $$"""{"kind":"nsis","path":{{Json(_dir)}}}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/import", $$"""{"kind":"wix","path":{{Json(Path.Combine(_dir, "none.wxs"))}}}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/import", """{"kind":"wix"}""")));
    }

    // ---- sign (no certificate: the command provider runs a harmless command) ---------------------------------

    [Fact]
    public async Task Sign_runs_the_command_provider_on_the_given_files()
    {
        var yaml = WriteProject("sign", "signing:\n  provider: command\n  command: cmd /c type {file}\n");
        var file = Path.Combine(_dir, "sign", "to-sign.txt");
        File.WriteAllText(file, "x");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/sign", $$"""{"path":{{Json(yaml)}},"files":["to-sign.txt"]}""");

        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        Assert.Equal("Command", result.GetProperty("provider").GetString());
        Assert.Equal([file], result.GetProperty("signed").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains(client.Notifications("installo/progress"), n => n.GetProperty("operation").GetString() == "sign");
    }

    [Fact]
    public async Task Sign_reports_a_failing_command_a_missing_file_and_a_project_without_signing_as_diagnostics()
    {
        var withSigning = WriteProject("sign-fail", "signing:\n  provider: command\n  command: cmd /c exit 3 {file}\n");
        var without = WriteProject("sign-none");
        var file = Path.Combine(_dir, "f.txt");
        File.WriteAllText(file, "x");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var failing = await Call(client, "installo/sign", $$"""{"path":{{Json(withSigning)}},"files":[{{Json(file)}}]}""");
        Assert.False(failing.GetProperty("success").GetBoolean());
        Assert.Contains(failing.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("severity").GetString() == "error");

        var missing = await Call(client, "installo/sign", $$"""{"path":{{Json(withSigning)}},"files":["nothing.bin"]}""");
        Assert.False(missing.GetProperty("success").GetBoolean());
        Assert.Contains(missing.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "INS5005");

        var none = await Call(client, "installo/sign", $$"""{"path":{{Json(without)}},"files":[{{Json(file)}}]}""");
        Assert.False(none.GetProperty("success").GetBoolean());
        Assert.Contains(none.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "INS5002");
    }

    [Fact]
    public async Task Sign_without_files_and_without_a_built_msi_is_refused_and_parse_errors_are_a_normal_result()
    {
        var yaml = WriteProject("sign-default", "signing:\n  provider: command\n  command: cmd /c type {file}\n");
        var broken = Path.Combine(_dir, "broken.yaml");
        File.WriteAllText(broken, "product: [");
        await using var client = new TestClient();
        await client.InitializeAsync();

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/sign", $$"""{"path":{{Json(yaml)}}}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/sign", "{}")));
        var parse = await Call(client, "installo/sign", $$"""{"path":{{Json(broken)}},"files":["x"]}""");
        Assert.False(parse.GetProperty("success").GetBoolean());
        Assert.True(parse.GetProperty("diagnostics").GetArrayLength() > 0);
    }

    // ---- outputs ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Outputs_writes_the_deployment_files_for_an_existing_msi()
    {
        var msi = BuildMsi("outputs");
        var yaml = Path.Combine(_dir, "outputs", "installo.yaml");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/outputs", $$"""{"path":{{Json(yaml)}},"msi":{{Json(msi)}},"output":"deploy"}""");

        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        var folder = result.GetProperty("folder").GetString()!;
        Assert.Equal(Path.Combine(_dir, "outputs", "deploy"), folder);
        var files = result.GetProperty("files").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.True(File.Exists(f) || Directory.Exists(f), f));
    }

    [Fact]
    public async Task Outputs_without_a_built_msi_says_to_build_first()
    {
        var yaml = WriteProject("outputs-none");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var response = await client.RequestAsync("installo/outputs", $$"""{"path":{{Json(yaml)}}}""");

        Assert.Equal(-32010, ErrorCode(response));
        Assert.Equal("msiMissing", response.GetProperty("error").GetProperty("data").GetProperty("reason").GetString());
    }

    // ---- patch (needs PatchWiz from the Windows SDK) ---------------------------------------------------------

    [Fact]
    public async Task Patch_validates_its_arguments()
    {
        var msi = BuildMsi("patch-args");
        await using var client = new TestClient();
        await client.InitializeAsync();

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/patch", "{}")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/patch", $$"""{"baseline":{{Json(msi)}},"target":{{Json(Path.Combine(_dir, "no.msi"))}},"output":"x.msp"}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/patch", $$"""{"baseline":{{Json(msi)}},"target":{{Json(msi)}}}""")));
    }

    [Fact]
    public async Task Patch_answers_with_a_result_object_and_diagnostics_when_the_tool_is_missing_or_the_patch_fails()
    {
        var baseline = BuildMsi("patch-a", "1.0.0");
        var target = BuildMsi("patch-b", "1.0.1");
        var output = Path.Combine(_dir, "update.msp");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/patch",
            $$"""{"baseline":{{Json(baseline)}},"target":{{Json(target)}},"output":{{Json(output)}},"alignProductCode":true,"noValidate":true,"displayName":"Fix"}""");

        Assert.Equal(JsonValueKind.Array, result.GetProperty("diagnostics").ValueKind);
        if (result.GetProperty("success").GetBoolean())
        {
            Assert.Equal(output, result.GetProperty("outputPath").GetString());
            var shown = await Call(client, "installo/patchShow", $$"""{"msp":{{Json(output)}}}""");
            Assert.False(string.IsNullOrEmpty(shown.GetProperty("patchCode").GetString()));
        }
        else
        {
            Assert.Contains(result.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("severity").GetString() == "error");
        }

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/patchShow", $$"""{"msp":{{Json(Path.Combine(_dir, "none.msp"))}}}""")));
    }

    // ---- transform -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Transform_creates_an_mst_that_transformShow_lists_and_reports_progress()
    {
        var msi = BuildMsi("transform");
        var mst = Path.Combine(_dir, "custom.mst");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/transform",
            $$"""{"msi":{{Json(msi)}},"output":{{Json(mst)}},"set":{"SERVER_URL":"https://example.test"},"noIce":true,"appliesTo":"exact"}""");

        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        Assert.Equal(mst, result.GetProperty("outputPath").GetString());
        Assert.True(File.Exists(mst));
        Assert.Contains(client.Notifications("installo/progress"), n => n.GetProperty("operation").GetString() == "transform");

        var shown = await Call(client, "installo/transformShow", $$"""{"mst":{{Json(mst)}},"msi":{{Json(msi)}}}""");
        Assert.Contains(shown.GetProperty("changes").EnumerateArray(), c => c.GetProperty("data").GetString()!.Contains("example.test"));
        Assert.True(shown.TryGetProperty("info", out _));
    }

    [Fact]
    public async Task Transform_validates_its_arguments()
    {
        var msi = BuildMsi("transform-args");
        await using var client = new TestClient();
        await client.InitializeAsync();

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/transform", "{}")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/transform", $$"""{"msi":{{Json(msi)}}}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/transform", $$"""{"msi":{{Json(msi)}},"output":"a.mst","appliesTo":"some"}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/transform", $$"""{"msi":{{Json(msi)}},"output":"a.mst","set":{"A":1} }""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/transform", $$"""{"msi":{{Json(msi)}},"output":"a.mst","disableFeatures":"x"}""")));
    }

    // ---- feed ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Feed_writes_a_feed_and_a_signature_that_verify_and_never_returns_the_key()
    {
        var msi = BuildMsi("feed");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Environment.SetEnvironmentVariable(_envName, key.ExportPkcs8PrivateKeyPem());
        var output = Path.Combine(_dir, "pub", "feed.json");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/feed",
            $$"""{"msi":{{Json(msi)}},"url":"https://example.com/tool.msi","keyEnv":"{{_envName}}","channel":"beta","notes":"Fixes","output":{{Json(output)}}}""");

        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal(output, result.GetProperty("feedPath").GetString());
        Assert.Equal("beta", result.GetProperty("channel").GetString());
        Assert.Equal("Tool App", result.GetProperty("product").GetString());
        Assert.Equal(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(msi))).ToLowerInvariant(), result.GetProperty("sha256").GetString());
        var bytes = File.ReadAllBytes(output);
        Installo.Updates.FeedSignature.Verify(bytes, File.ReadAllText(output + ".sig"), key.ExportSubjectPublicKeyInfoPem());
        Assert.DoesNotContain("PRIVATE", result.GetRawText() + Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Feed_refuses_http_urls_missing_or_double_keys_and_a_public_key()
    {
        var msi = BuildMsi("feed-bad");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await using var client = new TestClient();
        await client.InitializeAsync();

        var http = await client.RequestAsync("installo/feed", $$"""{"msi":{{Json(msi)}},"url":"http://example.com/a.msi","keyEnv":"{{_envName}}"}""");
        Assert.Equal(-32602, ErrorCode(http));
        Assert.Contains("https", http.GetProperty("error").GetProperty("message").GetString());
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/feed", $$"""{"msi":{{Json(msi)}},"url":"https://example.com/a.msi"}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/feed", $$"""{"msi":{{Json(msi)}},"url":"https://example.com/a.msi","keyEnv":"{{_envName}}","keyFile":"x.pem"}""")));
        var unset = await client.RequestAsync("installo/feed", $$"""{"msi":{{Json(msi)}},"url":"https://example.com/a.msi","keyEnv":"{{_envName}}"}""");
        Assert.Equal(-32602, ErrorCode(unset));
        Assert.Contains(_envName, unset.GetProperty("error").GetProperty("message").GetString());

        Environment.SetEnvironmentVariable(_envName, key.ExportSubjectPublicKeyInfoPem());
        var pub = await client.RequestAsync("installo/feed", $$"""{"msi":{{Json(msi)}},"url":"https://example.com/a.msi","keyEnv":"{{_envName}}"}""");
        Assert.Equal(-32010, ErrorCode(pub));
        Assert.Equal("feedInvalid", pub.GetProperty("error").GetProperty("data").GetProperty("reason").GetString());
        Assert.False(File.Exists(Path.Combine(_dir, "feed-bad", "feed.json")));
    }

    // ---- relative paths --------------------------------------------------------------------------------------

    [Fact]
    public async Task Relative_paths_resolve_against_the_folder_of_the_document_uri()
    {
        var msi = BuildMsi("rel");
        var root = Path.GetDirectoryName(msi)!;
        var uri = Json(new Uri(Path.Combine(root, "installo.yaml")).AbsoluteUri);
        File.WriteAllText(Path.Combine(root, "Package.wxs"), """
            <Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
              <Package Name="Rel Demo" Manufacturer="Acme" Version="1.0.0" UpgradeCode="3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21" />
            </Wix>
            """);
        File.WriteAllText(Path.Combine(root, "fail.log"), "MSI (s) (C0:D4) [10:00:15:600]: MainEngineThread is returning 1603\n");
        File.WriteAllText(Path.Combine(root, "notes.txt"), "Fixes");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Environment.SetEnvironmentVariable(_envName, key.ExportPkcs8PrivateKeyPem());
        await using var client = new TestClient();
        await client.InitializeAsync();

        var imported = await Call(client, "installo/import", $$"""{"uri":{{uri}},"kind":"wix","path":"Package.wxs","output":"out.yaml"}""");
        Assert.Contains("Rel Demo", imported.GetProperty("yaml").GetString());

        var log = await Call(client, "installo/analyzeLog", $$"""{"uri":{{uri}},"path":"fail.log"}""");
        Assert.Equal("failed", log.GetProperty("outcome").GetString());

        var transform = await Call(client, "installo/transform", $$"""{"uri":{{uri}},"msi":"out.msi","output":"custom.mst","set":{"SERVER_URL":"x"},"noIce":true}""");
        Assert.True(transform.GetProperty("success").GetBoolean(), transform.GetRawText());
        Assert.Equal(Path.Combine(root, "custom.mst"), transform.GetProperty("outputPath").GetString());
        await Call(client, "installo/transformShow", $$"""{"uri":{{uri}},"mst":"custom.mst","msi":"out.msi"}""");

        var feed = await Call(client, "installo/feed",
            $$"""{"uri":{{uri}},"msi":"out.msi","url":"https://example.com/tool.msi","keyEnv":"{{_envName}}","notesFile":"notes.txt","output":"pub/feed.json"}""");
        Assert.Equal(Path.Combine(root, "pub", "feed.json"), feed.GetProperty("feedPath").GetString());

        var missing = await client.RequestAsync("installo/patch", $$"""{"uri":{{uri}},"baseline":"out.msi","target":"none.msi","output":"u.msp"}""");
        Assert.Equal(-32602, ErrorCode(missing));
        Assert.Contains(Path.Combine(root, "none.msi"), missing.GetProperty("error").GetProperty("message").GetString());
    }

    // ---- analyzeLog, doctor, explain -------------------------------------------------------------------------

    [Fact]
    public async Task AnalyzeLog_returns_the_structured_result_of_the_analyzer()
    {
        var log = Path.Combine(_dir, "fail.log");
        var body = "Action start 10:00:05: StartServices.\n"
            + "Error 1920. Service 'Acme' (Acme) failed to start. Verify that you have sufficient privileges to start system services.\n"
            + "Action ended 10:00:12: StartServices. Return value 3.\n"
            + "MSI (s) (C0:D4) [10:00:15:600]: MainEngineThread is returning 1603\n";
        File.WriteAllBytes(log, [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(body)]);
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/analyzeLog", $$"""{"path":{{Json(log)}}}""");

        Assert.Equal("failed", result.GetProperty("outcome").GetString());
        Assert.Equal("StartServices", result.GetProperty("failingAction").GetString());
        Assert.Equal(1920, result.GetProperty("primaryError").GetProperty("code").GetInt32());
        Assert.False(string.IsNullOrEmpty(result.GetProperty("explanation").GetProperty("fix").GetString()));
        Assert.False(result.GetProperty("succeeded").GetBoolean());

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/analyzeLog", $$"""{"path":{{Json(Path.Combine(_dir, "none.log"))}}}""")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/analyzeLog", "{}")));
    }

    [Fact]
    public async Task Doctor_checks_the_environment_or_one_installed_product()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var environment = await Call(client, "installo/doctor", "{}");
        Assert.Equal("environment", environment.GetProperty("kind").GetString());
        var checks = environment.GetProperty("checks").EnumerateArray().ToList();
        Assert.Contains(checks, c => c.GetProperty("id").GetString() == "msi" && c.GetProperty("status").GetString() == "ok");
        Assert.Equal(checks.All(c => c.GetProperty("status").GetString() != "warning"), environment.GetProperty("healthy").GetBoolean());

        var product = await Call(client, "installo/doctor", """{"product":"{00000000-1111-2222-3333-444444444444}"}""");
        Assert.Equal("product", product.GetProperty("kind").GetString());
        Assert.False(product.GetProperty("product").GetProperty("found").GetBoolean());
        Assert.False(product.GetProperty("healthy").GetBoolean());
    }

    [Fact]
    public async Task Explain_describes_a_diagnostic_code_and_handles_unknown_and_ice_codes()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var known = await Call(client, "installo/explain", """{"code":"ins1002"}""");
        Assert.True(known.GetProperty("found").GetBoolean());
        Assert.Equal("INS1002", known.GetProperty("code").GetString());
        Assert.Equal("error", known.GetProperty("severity").GetString());
        Assert.False(string.IsNullOrWhiteSpace(known.GetProperty("meaning").GetString()));
        Assert.EndsWith("docs/diagnostics.md#ins1002", known.GetProperty("href").GetString());

        var ice = await Call(client, "installo/explain", """{"code":"ICE03"}""");
        Assert.True(ice.GetProperty("found").GetBoolean());
        Assert.Equal("ICE codes", ice.GetProperty("area").GetString());

        var unknown = await Call(client, "installo/explain", """{"code":"INS0000"}""");
        Assert.False(unknown.GetProperty("found").GetBoolean());

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/explain", "{}")));
    }

    [Fact]
    public async Task Explain_describes_an_msi_when_given_one()
    {
        var msi = BuildMsi("explain");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/explain", $$"""{"msi":{{Json(msi)}}}""");

        Assert.Equal("msi", result.GetProperty("kind").GetString());
        Assert.Equal("Tool App", result.GetProperty("explanation").GetProperty("productName").GetString());
    }

    // ---- quick fixes -----------------------------------------------------------------------------------------

    private static string Apply(string text, JsonElement fix)
    {
        var document = new TextDocument(text);
        var edits = fix.GetProperty("edits").EnumerateArray()
            .Select(e => (Start: Offset(document, e.GetProperty("range").GetProperty("start")), End: Offset(document, e.GetProperty("range").GetProperty("end")), Text: e.GetProperty("newText").GetString()!))
            .OrderByDescending(e => e.Start)
            .ToList();
        foreach (var edit in edits)
        {
            text = string.Concat(text.AsSpan(0, edit.Start), edit.Text, text.AsSpan(edit.End));
        }

        return text;
    }

    private static int Offset(TextDocument document, JsonElement position) =>
        document.OffsetAt(new TextPosition(position.GetProperty("line").GetInt32(), position.GetProperty("character").GetInt32()));

    private static async Task<List<JsonElement>> Fixes(TestClient client, string text)
    {
        var result = await Call(client, "installo/quickFixes", $$"""{"text":{{Json(text)}},"path":{{Json(Path.Combine(Path.GetTempPath(), "installo.yaml"))}}}""");
        return result.GetProperty("fixes").EnumerateArray().ToList();
    }

    private static string Errors(string text) =>
        string.Join("; ", ProjectLoader.LoadText(text, Path.Combine(Path.GetTempPath(), "installo.yaml")).Diagnostics.Where(d => d.Severity == Installo.Core.Diagnostics.Severity.Error).Select(d => d.Code));

    [Fact]
    public async Task QuickFix_inserts_a_missing_upgradeCode_and_the_result_parses()
    {
        const string text = "schemaVersion: 1\nproduct:\n  name: A\n  manufacturer: B\n  version: 1.0.0\nfiles:\n  - source: ./x\n";
        await using var client = new TestClient();
        await client.InitializeAsync();

        var fix = Assert.Single(await Fixes(client, text), f => f.GetProperty("code").GetString() == "INS1010");

        Assert.Equal("Add a new upgradeCode", fix.GetProperty("title").GetString());
        var fixedText = Apply(text, fix);
        Assert.Matches(@"product:\n  upgradeCode: [0-9A-F]{8}-", fixedText);
        Assert.DoesNotContain("INS1010", Errors(fixedText));
    }

    [Fact]
    public async Task QuickFix_renames_an_unknown_key_with_a_close_match()
    {
        const string text = "schemaVersion: 1\nproduct:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 7A1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F61\nplatfrom: x64\nfiles:\n  - source: ./x\n";
        await using var client = new TestClient();
        await client.InitializeAsync();

        var fix = Assert.Single(await Fixes(client, text), f => f.GetProperty("code").GetString() == "INS1002");

        Assert.Equal("Rename 'platfrom' to 'platform'", fix.GetProperty("title").GetString());
        var fixedText = Apply(text, fix);
        Assert.Contains("\nplatform: x64\n", fixedText);
        Assert.DoesNotContain("INS1002", Errors(fixedText));
    }

    [Fact]
    public async Task QuickFix_adds_placeholders_for_missing_product_fields_in_a_block_mapping()
    {
        const string text = "schemaVersion: 1\r\nproduct:\r\n  version: 1.0.0\r\n  upgradeCode: 7A1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F61\r\nfiles:\r\n  - source: ./x\r\n";
        await using var client = new TestClient();
        await client.InitializeAsync();

        var fixes = await Fixes(client, text);

        var name = Assert.Single(fixes, f => f.GetProperty("title").GetString()!.Contains("'name'"));
        var manufacturer = Assert.Single(fixes, f => f.GetProperty("title").GetString()!.Contains("'manufacturer'"));
        var withName = Apply(text, name);
        Assert.Contains("  name: \"My Product\"\r\n  version", withName);
        Assert.Contains("  manufacturer: \"My Company\"\r\n", Apply(text, manufacturer));
        Assert.DoesNotContain("'product.name'", string.Join(" ", ProjectLoader.LoadText(withName, "x.yaml").Diagnostics.Select(d => d.Message)));
    }

    [Fact]
    public async Task QuickFix_replaces_an_invalid_guid_and_keeps_quotes()
    {
        const string text = "schemaVersion: 1\nproduct:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: \"not-a-guid\"\nfiles:\n  - source: ./x\n";
        await using var client = new TestClient();
        await client.InitializeAsync();

        var fix = Assert.Single(await Fixes(client, text), f => f.GetProperty("code").GetString() == "INS1006");

        var fixedText = Apply(text, fix);
        Assert.Matches("upgradeCode: \"[0-9A-F]{8}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{4}-[0-9A-F]{12}\"\n", fixedText);
        Assert.DoesNotContain("INS1006", Errors(fixedText));
    }

    [Fact]
    public async Task QuickFix_inserts_a_missing_key_into_a_sequence_item_after_its_first_line()
    {
        const string text = "schemaVersion: 1\nproduct:\n  name: A\n  manufacturer: B\n  version: 1.0.0\n  upgradeCode: 7A1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F61\nfiles:\n  - target: sub\n";
        await using var client = new TestClient();
        await client.InitializeAsync();

        var fix = Assert.Single(await Fixes(client, text), f => f.GetProperty("title").GetString()!.Contains("'source'"));

        var fixedText = Apply(text, fix);
        Assert.Contains("  - target: sub\n    source: ./publish", fixedText);
        Assert.DoesNotContain("INS1003", Errors(fixedText));
    }

    [Fact]
    public async Task QuickFix_offers_nothing_for_a_missing_source_folder_and_for_a_valid_document()
    {
        var yaml = WriteProject("fixes-none");
        File.WriteAllText(yaml, File.ReadAllText(yaml).Replace("./payload", "./does-not-exist"));
        await using var client = new TestClient();
        await client.InitializeAsync();

        var missingSource = await Call(client, "installo/quickFixes", $$"""{"path":{{Json(yaml)}}}""");
        Assert.Empty(missingSource.GetProperty("fixes").EnumerateArray());

        var valid = await Call(client, "installo/quickFixes", $$"""{"path":{{Json(WriteProject("fixes-valid"))}}}""");
        Assert.Empty(valid.GetProperty("fixes").EnumerateArray());

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/quickFixes", "{}")));
    }

    [Fact]
    public async Task QuickFix_uses_the_unsaved_text_of_an_open_document_and_reports_the_diagnostic_it_answers()
    {
        var yaml = WriteProject("fixes-open");
        var uri = new Uri(yaml).AbsoluteUri;
        await using var client = new TestClient();
        await client.InitializeAsync();
        await client.OpenAsync(uri, "schemaVersion: 1\nproduct:\n  name: A\n  manufacturer: B\n  version: 1.0.0\nfiles:\n  - source: ./x\n");

        var result = await Call(client, "installo/quickFixes", $$"""{"uri":{{Json(uri)}}}""");

        var fix = Assert.Single(result.GetProperty("fixes").EnumerateArray());
        Assert.Equal("INS1010", fix.GetProperty("code").GetString());
        Assert.Equal("INS1010", fix.GetProperty("diagnostic").GetProperty("code").GetString());
        Assert.Equal(1, fix.GetProperty("edits").GetArrayLength());
        Assert.True(fix.GetProperty("diagnostic").TryGetProperty("range", out _));
    }

    // ---- suggest ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Suggest_returns_suggestions_for_a_publish_folder_resolved_against_the_document_folder()
    {
        var publish = Path.Combine(_dir, "proj", "publish");
        Directory.CreateDirectory(publish);
        File.WriteAllText(Path.Combine(publish, "App.runtimeconfig.json"), """{"runtimeOptions":{"framework":{"name":"Microsoft.WindowsDesktop.App","version":"8.0.0"}}}""");
        File.WriteAllText(Path.Combine(publish, "LICENSE.txt"), "MIT");
        var uri = new Uri(Path.Combine(_dir, "proj", "installo.yaml")).AbsoluteUri;
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = await Call(client, "installo/suggest", $$"""{"uri":{{Json(uri)}},"publishDir":"publish"}""");

        var list = result.GetProperty("suggestions").EnumerateArray().ToList();
        var prerequisite = Assert.Single(list, s => s.GetProperty("kind").GetString() == "prerequisite");
        Assert.Equal("prerequisites:\n  - id: dotnet-desktop-8\n", prerequisite.GetProperty("yaml").GetString());
        Assert.Equal("high", prerequisite.GetProperty("confidence").GetString());
        Assert.False(string.IsNullOrWhiteSpace(prerequisite.GetProperty("title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(prerequisite.GetProperty("reason").GetString()));
        var license = Assert.Single(list, s => s.GetProperty("kind").GetString() == "license");
        Assert.Contains("license: ./publish/LICENSE.txt", license.GetProperty("yaml").GetString());
    }

    [Fact]
    public async Task Suggest_validates_its_arguments_and_returns_an_empty_list_for_a_missing_folder()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/suggest", "{}")));
        Assert.Equal(-32602, ErrorCode(await client.RequestAsync("installo/suggest", $$"""{"publishDir":{{Json(_dir)}},"projectPath":"missing.csproj"}""")));
        var none = await Call(client, "installo/suggest", $$"""{"publishDir":{{Json(Path.Combine(_dir, "nope"))}}}""");
        Assert.Empty(none.GetProperty("suggestions").EnumerateArray());
    }

    [Fact]
    public async Task New_methods_need_initialize_and_unknown_methods_are_still_refused()
    {
        await using var client = new TestClient();

        Assert.Equal(-32002, ErrorCode(await client.RequestAsync("installo/suggest", "{}")));
        await client.InitializeAsync();
        Assert.Equal(-32601, ErrorCode(await client.RequestAsync("installo/nonsense", "{}")));
    }
}
