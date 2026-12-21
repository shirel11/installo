using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Parsing;

namespace Installo.Server.Tests;

public sealed class OperationTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-srv-ops-" + Guid.NewGuid().ToString("N"));

    public OperationTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Json(string text) => JsonSerializer.Serialize(text);

    private string WriteProject(string folder, string version)
    {
        var root = Path.Combine(_dir, folder);
        Directory.CreateDirectory(Path.Combine(root, "payload"));
        File.WriteAllText(Path.Combine(root, "payload", "readme.txt"), "hello " + version);
        var yaml = Path.Combine(root, "installo.yaml");
        File.WriteAllText(yaml, $"""
            schemaVersion: 1
            product:
              name: Server App
              manufacturer: Test Co
              version: {version}
              upgradeCode: 7A1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F61
            platform: x64
            scope: perMachine
            files:
              - source: ./payload
            """.Replace("\r\n", "\n") + "\n");
        return yaml;
    }

    private string BuildMsi(string folder, string version)
    {
        var yaml = WriteProject(folder, version);
        var project = ProjectParser.ParseFile(yaml).Project!;
        var msi = Path.Combine(_dir, folder, "out.msi");
        var result = MsiBuilder.Build(project, new BuildOptions(msi, Path.Combine(_dir, folder, "obj")));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return msi;
    }

    [Fact]
    public async Task Model_returns_the_parsed_project_and_diagnostics()
    {
        var yaml = WriteProject("model", "1.2.3");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/model", $$"""{"path":{{Json(yaml)}}}"""));
        Assert.True(result.GetProperty("ok").GetBoolean());
        var model = result.GetProperty("model");
        Assert.Equal("Server App", model.GetProperty("product").GetProperty("name").GetString());
        Assert.Equal("perMachine", model.GetProperty("scope").GetString());
        Assert.Equal(1, model.GetProperty("files").GetArrayLength());
        Assert.Equal(0, result.GetProperty("diagnostics").EnumerateArray().Count(d => d.GetProperty("severity").GetString() == "error"));
    }

    [Fact]
    public async Task Model_uses_the_text_of_an_open_document_and_reports_errors_without_a_model()
    {
        var yaml = WriteProject("model2", "1.0.0");
        var uri = new Uri(yaml).AbsoluteUri;
        await using var client = new TestClient();
        await client.InitializeAsync();
        await client.OpenAsync(uri, "product: [\n");

        var result = TestClient.Result(await client.RequestAsync("installo/model", $$"""{"uri":{{Json(uri)}}}"""));
        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.False(result.TryGetProperty("model", out _));
        var first = result.GetProperty("diagnostics")[0];
        Assert.StartsWith("INS1", first.GetProperty("code").GetString());
        Assert.True(first.GetProperty("line").GetInt32() >= 1);
        Assert.True(first.TryGetProperty("range", out _));
    }

    [Fact]
    public async Task Build_produces_an_msi_and_streams_progress()
    {
        var yaml = WriteProject("build", "1.0.0");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var (id, response) = client.StartRequest("installo/build", $$"""{"path":{{Json(yaml)}},"noValidate":true}""");
        var result = TestClient.Result(await response);
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        var msi = result.GetProperty("msiPath").GetString()!;
        Assert.True(File.Exists(msi));
        Assert.EndsWith("Server App-1.0.0-x64.msi", msi);

        var steps = client.Notifications("installo/progress").Where(p => p.GetProperty("requestId").GetInt64() == id).ToList();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], steps.Select(s => s.GetProperty("step").GetInt32()).ToArray());
        Assert.All(steps, s =>
        {
            Assert.Equal(8, s.GetProperty("total").GetInt32());
            Assert.Equal("build", s.GetProperty("operation").GetString());
            Assert.False(string.IsNullOrEmpty(s.GetProperty("message").GetString()));
        });
    }

    [BootstrapperFact]
    public async Task Build_of_a_project_with_prerequisites_also_builds_setup_exe_with_its_accent()
    {
        var yaml = WriteProject("bundle", "1.0.0");
        File.AppendAllText(yaml, "prerequisites:\n  - webview2\nbundle:\n  accent: \"#C42B1C\"\n");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var (id, response) = client.StartRequest("installo/build", $$"""{"path":{{Json(yaml)}},"noValidate":true,"noOutputs":true}""");
        var result = TestClient.Result(await response);
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        var bundle = result.GetProperty("bundlePath").GetString()!;
        Assert.EndsWith("-setup.exe", bundle);
        Assert.True(File.Exists(bundle));

        // The manifest is embedded as UTF-8 JSON in the bundle; the accent from the YAML must reach it.
        Assert.Contains("\"#C42B1C\"", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(bundle)));

        // The bundle is part of step 7: the step numbers still run 1..8 once each.
        var steps = client.Notifications("installo/progress").Where(p => p.GetProperty("requestId").GetInt64() == id).Select(s => s.GetProperty("step").GetInt32()).Distinct();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8], steps.ToArray());
    }

    [Fact]
    public async Task Build_with_prerequisites_makes_only_the_msi_unless_the_bundle_is_enabled()
    {
        var yaml = WriteProject("msi-only", "1.0.0");
        File.AppendAllText(yaml, "prerequisites:\n  - webview2\n");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/build", $$"""{"path":{{Json(yaml)}},"noValidate":true,"noOutputs":true}"""));
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        Assert.False(result.TryGetProperty("bundlePath", out var bundle) && bundle.ValueKind == JsonValueKind.String);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(yaml)!, "*-setup.exe", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Build_resolves_a_relative_output_against_the_project_folder_not_the_working_folder()
    {
        var yaml = WriteProject("relout", "1.0.0");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/build", $$"""{"path":{{Json(yaml)}},"output":"dist/app.msi","noValidate":true,"noOutputs":true}"""));
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        var expected = Path.Combine(Path.GetDirectoryName(yaml)!, "dist", "app.msi");
        Assert.Equal(expected, result.GetProperty("msiPath").GetString());
        Assert.True(File.Exists(expected));
    }

    [Fact]
    public async Task Build_uses_the_unsaved_text_of_an_open_document()
    {
        var yaml = WriteProject("unsaved", "1.0.0");
        var uri = new Uri(yaml).AbsoluteUri;
        await using var client = new TestClient();
        await client.InitializeAsync();
        await client.OpenAsync(uri, File.ReadAllText(yaml).Replace("version: 1.0.0", "version: 3.2.1"));

        var result = TestClient.Result(await client.RequestAsync("installo/build", $$"""{"uri":{{Json(uri)}},"noValidate":true,"noOutputs":true}"""));
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        Assert.EndsWith("Server App-3.2.1-x64.msi", result.GetProperty("msiPath").GetString());
    }

    [Fact]
    public async Task Build_of_a_broken_project_returns_diagnostics_not_an_error()
    {
        var yaml = WriteProject("broken", "1.0.0");
        File.WriteAllText(yaml, "product: [\n");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/build", $$"""{"path":{{Json(yaml)}}}"""));
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.False(result.TryGetProperty("msiPath", out _));
        Assert.NotEqual(0, result.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public async Task Build_runs_the_upgrade_guard_when_a_baseline_is_given()
    {
        var baseline = BuildMsi("old", "1.0.0");
        var yaml = WriteProject("new", "1.1.0");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/build", $$"""{"path":{{Json(yaml)}},"noValidate":true,"baseline":{{Json(baseline)}}}"""));
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        Assert.True(File.Exists(result.GetProperty("upgradeReportPath").GetString()));
    }

    [Fact]
    public async Task Validate_runs_ice_on_an_msi()
    {
        var msi = BuildMsi("ice", "1.0.0");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/validate", $$"""{"msi":{{Json(msi)}}}"""));
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        Assert.Equal(JsonValueKind.Array, result.GetProperty("diagnostics").ValueKind);

        var missing = await client.RequestAsync("installo/validate", $$"""{"msi":{{Json(Path.Combine(_dir, "nope.msi"))}}}""");
        Assert.Equal(-32602, missing.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Diff_compares_two_msis_and_returns_the_markdown_report()
    {
        var previous = BuildMsi("v1", "1.0.0");
        var current = BuildMsi("v2", "1.1.0");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/diff", $$"""{"previous":{{Json(previous)}},"current":{{Json(current)}}}"""));
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        var report = result.GetProperty("report").GetString()!;
        Assert.Contains("# Upgrade report", report);
        Assert.Contains("version 1.1.0", report);
        Assert.Equal(JsonValueKind.Array, result.GetProperty("diagnostics").ValueKind);
    }

    [Fact]
    public async Task Preview_without_the_dll_returns_a_clear_error()
    {
        var empty = Path.Combine(_dir, "no-native");
        Directory.CreateDirectory(empty);
        await using var client = new TestClient(new ServerOptions { PreviewDllDirectory = empty, PreviewDebounce = TimeSpan.Zero });
        await client.InitializeAsync();

        var response = await client.RequestAsync("installo/preview", """{"page":"welcome","lang":"en"}""");
        var error = response.GetProperty("error");
        Assert.Equal(-32010, error.GetProperty("code").GetInt32());
        Assert.Contains("build-native.ps1", error.GetProperty("message").GetString());
        Assert.Equal("previewDllMissing", error.GetProperty("data").GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Preview_with_a_dll_that_has_no_preview_export_explains_how_to_rebuild()
    {
        var folder = Path.Combine(_dir, "native", "x64");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "InstalloEmbeddedUi.dll"), "MZ not a real dll");
        await using var client = new TestClient(new ServerOptions { PreviewDllDirectory = Path.Combine(_dir, "native"), PreviewDebounce = TimeSpan.Zero });
        await client.InitializeAsync();

        var response = await client.RequestAsync("installo/preview", """{"page":"folder","lang":"he","dark":true,"scale":1.5}""");
        var error = response.GetProperty("error");
        Assert.Equal("previewExportMissing", error.GetProperty("data").GetProperty("reason").GetString());
        Assert.Contains("build-native.ps1", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Preview_renders_a_png_and_caches_it_when_the_preview_dll_is_built()
    {
        // Optional: needs the preview DLL from build-native.ps1 and a desktop session. Without it there is nothing to check.
        var dll = Installo.Core.Build.EmbeddedUi.EmbeddedUiLocator.FindDll("x64", preview: true);
        if (dll is null || !System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(dll.FullName)).Contains("PreviewEmbeddedUIW", StringComparison.Ordinal))
        {
            return;
        }

        await using var client = new TestClient();
        await client.InitializeAsync();
        var first = TestClient.Result(await client.RequestAsync("installo/preview", """{"page":"welcome","lang":"he","dark":true}"""));
        Assert.Equal("image/png", first.GetProperty("mimeType").GetString());
        Assert.False(first.GetProperty("cached").GetBoolean());
        var png = Convert.FromBase64String(first.GetProperty("png").GetString()!);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);
        Assert.True(first.GetProperty("width").GetInt32() > 100);

        var second = TestClient.Result(await client.RequestAsync("installo/preview", """{"page":"welcome","lang":"he","dark":true}"""));
        Assert.True(second.GetProperty("cached").GetBoolean());
    }

    [Fact]
    public async Task Preview_rejects_unknown_pages_and_languages()
    {
        await using var client = new TestClient(new ServerOptions { PreviewDllDirectory = _dir });
        await client.InitializeAsync();

        var page = await client.RequestAsync("installo/preview", """{"page":"nope","lang":"en"}""");
        Assert.Equal(-32602, page.GetProperty("error").GetProperty("code").GetInt32());
        var lang = await client.RequestAsync("installo/preview", """{"page":"welcome","lang":"xx"}""");
        Assert.Equal(-32602, lang.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task TryUi_rejects_bad_parameters_and_reports_a_missing_project_without_opening_a_window()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var mode = await client.RequestAsync("installo/tryUi", """{"mode":"sometimes"}""");
        Assert.Equal(-32602, mode.GetProperty("error").GetProperty("code").GetInt32());
        var theme = await client.RequestAsync("installo/tryUi", """{"theme":"blue"}""");
        Assert.Equal(-32602, theme.GetProperty("error").GetProperty("code").GetInt32());

        var none = TestClient.Result(await client.RequestAsync("installo/tryUi", """{"mode":"upgrade","language":"he","theme":"dark"}"""));
        Assert.False(none.GetProperty("started").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(none.GetProperty("error").GetString()));
    }

    private static bool PreviewDllBuilt()
    {
        var dll = Installo.Core.Build.EmbeddedUi.EmbeddedUiLocator.FindDll("x64", preview: true);
        return dll is not null && System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(dll.FullName)).Contains("PreviewEmbeddedUIW", StringComparison.Ordinal);
    }

    private const string PagesYaml = """
        schemaVersion: 1
        product:
          name: Zebra Studio
          manufacturer: Stripe Works
          version: 3.1.4
          upgradeCode: 7A1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F61
          license: LICENSE.md
        platform: x64
        scope: perMachine
        files:
          - source: ./payload
        ui:
          logo: logo.png
        pages:
          - id: database
            title: Database connection
            fields:
              - id: DB_SERVER
                label: Server
                type: text
                default: db.zebra.test
        """;

    private async Task<(string Uri, string Yaml)> OpenPreviewProjectAsync(TestClient client, string folder, string text)
    {
        var root = Path.Combine(_dir, folder);
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "LICENSE.md"), "# Zebra terms\n\nUse stripes responsibly.");
        // 1x1 transparent PNG.
        File.WriteAllBytes(Path.Combine(root, "logo.png"), Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg=="));
        var yaml = Path.Combine(root, "installo.yaml");
        File.WriteAllText(yaml, text.Replace("\r\n", "\n") + "\n");
        var uri = new Uri(yaml).AbsoluteUri;
        await client.OpenAsync(uri, text);
        return (uri, yaml);
    }

    [Fact]
    public async Task Preview_rejects_custom_pages_that_the_document_does_not_have()
    {
        await using var client = new TestClient(new ServerOptions { PreviewDllDirectory = _dir, PreviewDebounce = TimeSpan.Zero, PreviewTimeout = TimeSpan.FromSeconds(90) });
        await client.InitializeAsync();
        var (uri, _) = await OpenPreviewProjectAsync(client, "custom-bad", PagesYaml);

        foreach (var page in new[] { "custom:nope", "custom:..\\..\\x", "custom:", "custom:a b", "custom:1abc" })
        {
            var response = await client.RequestAsync("installo/preview", $$"""{"page":{{Json(page)}},"lang":"en","uri":{{Json(uri)}}}""");
            Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
        }

        // Without a readable document there is nothing to take the page from.
        var none = await client.RequestAsync("installo/preview", """{"page":"custom:database","lang":"en"}""");
        Assert.Equal(-32602, none.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Preview_draws_the_real_project_and_a_custom_page_and_falls_back_to_sample_text()
    {
        // Optional: needs the preview DLL from build-native.ps1 and a desktop session.
        if (!PreviewDllBuilt())
        {
            return;
        }

        await using var client = new TestClient();
        await client.InitializeAsync();
        var (uri, yaml) = await OpenPreviewProjectAsync(client, "real", PagesYaml);

        var sample = TestClient.Result(await client.RequestAsync("installo/preview", """{"page":"welcome","lang":"en"}"""));
        Assert.True(sample.GetProperty("usedSample").GetBoolean());
        Assert.Equal("noDocument", sample.GetProperty("reason").GetString());

        var real = TestClient.Result(await client.RequestAsync("installo/preview", $$"""{"page":"welcome","lang":"en","uri":{{Json(uri)}}}"""));
        Assert.False(real.GetProperty("usedSample").GetBoolean());
        Assert.Equal("modern", real.GetProperty("style").GetString());
        Assert.NotEqual(sample.GetProperty("png").GetString(), real.GetProperty("png").GetString());
        var again = TestClient.Result(await client.RequestAsync("installo/preview", $$"""{"page":"welcome","lang":"en","uri":{{Json(uri)}}}"""));
        Assert.True(again.GetProperty("cached").GetBoolean());

        // An edit of the open document changes the cache key.
        var renamed = PagesYaml.Replace("Zebra Studio", "Giraffe Studio");
        await client.ChangeAsync(uri, renamed, 2);
        var edited = TestClient.Result(await client.RequestAsync("installo/preview", $$"""{"page":"welcome","lang":"en","uri":{{Json(uri)}}}"""));
        Assert.False(edited.GetProperty("cached").GetBoolean());
        Assert.NotEqual(real.GetProperty("png").GetString(), edited.GetProperty("png").GetString());

        var custom = TestClient.Result(await client.RequestAsync("installo/preview", $$"""{"page":"custom:database","lang":"en","uri":{{Json(uri)}}}"""));
        Assert.False(custom.GetProperty("usedSample").GetBoolean());
        Assert.Equal(0x89, Convert.FromBase64String(custom.GetProperty("png").GetString()!)[0]);

        // A document that does not parse draws sample text and says why.
        await client.ChangeAsync(uri, "product: [", 3);
        var broken = TestClient.Result(await client.RequestAsync("installo/preview", $$"""{"page":"welcome","lang":"en","uri":{{Json(uri)}}}"""));
        Assert.True(broken.GetProperty("usedSample").GetBoolean());
        Assert.Contains("could not be parsed", broken.GetProperty("reason").GetString());
        Assert.True(File.Exists(yaml));
    }

    [Fact]
    public async Task Test_without_a_sandbox_host_returns_an_error()
    {
        var yaml = WriteProject("t0", "1.0.0");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var response = await client.RequestAsync("installo/test", $$"""{"path":{{Json(yaml)}}}""");
        Assert.Equal("testUnavailable", response.GetProperty("error").GetProperty("data").GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Test_streams_progress_and_returns_the_result_object()
    {
        var msi = BuildMsi("t1", "1.0.0");
        SandboxTestRequest? seen = null;
        var hooks = new ServerHooks
        {
            RunSandboxTest = (request, progress, _) =>
            {
                seen = request;
                progress.Report("Starting Windows Sandbox");
                progress.Report("Waiting for results");
                return new SandboxTestResult(
                    false,
                    @"C:\logs",
                    [new SandboxTestStep("install", 0, true, "install.log"), new SandboxTestStep("uninstall", 1603, false, "uninstall.log")],
                    [@"C:\Program Files\Test Co\Server App\readme.txt"],
                    "");
            },
        };
        await using var client = new TestClient(new ServerOptions { Hooks = hooks });
        await client.InitializeAsync();

        var (id, response) = client.StartRequest("installo/test", $$"""{"msi":{{Json(msi)}},"timeoutMinutes":3,"keepOpen":true}""");
        var result = TestClient.Result(await response);
        Assert.Equal(msi, seen!.MsiPath);
        Assert.Equal(3, seen.TimeoutMinutes);
        Assert.True(seen.KeepOpen);
        Assert.True(result.GetProperty("started").GetBoolean());
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Equal(2, result.GetProperty("steps").GetArrayLength());
        Assert.Equal("uninstall", result.GetProperty("steps")[1].GetProperty("name").GetString());
        Assert.Single(result.GetProperty("leftovers").EnumerateArray());
        var codes = result.GetProperty("diagnostics").EnumerateArray().Select(d => d.GetProperty("code").GetString()!).ToArray();
        Assert.Equal(["INS7001", "INS7003"], codes);

        var progress = client.Notifications("installo/progress").Where(p => p.GetProperty("requestId").GetInt64() == id).ToList();
        Assert.True(progress.Count >= 4);
        Assert.Equal(progress.Select(p => p.GetProperty("step").GetInt32()).Order().ToArray(), progress.Select(p => p.GetProperty("step").GetInt32()).ToArray());
        Assert.All(progress, p => Assert.Equal("test", p.GetProperty("operation").GetString()));
    }

    [Fact]
    public async Task Cancel_request_stops_a_running_operation()
    {
        var msi = BuildMsi("t2", "1.0.0");
        var started = new TaskCompletionSource();
        var hooks = new ServerHooks
        {
            RunSandboxTest = (_, _, ct) =>
            {
                started.TrySetResult();
                ct.WaitHandle.WaitOne(TimeSpan.FromSeconds(20));
                ct.ThrowIfCancellationRequested();
                throw new InvalidOperationException("The cancel request never arrived.");
            },
        };
        await using var client = new TestClient(new ServerOptions { Hooks = hooks });
        await client.InitializeAsync();

        var (id, response) = client.StartRequest("installo/test", $$"""{"msi":{{Json(msi)}}}""");
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await client.NotifyAsync("$/cancelRequest", $$"""{"id":{{id}}}""");
        var error = (await response).GetProperty("error");
        Assert.Equal(-32800, error.GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Test_passes_properties_to_the_sandbox_host_and_rejects_bad_ones()
    {
        var msi = BuildMsi("t2", "1.0.0");
        SandboxTestRequest? seen = null;
        var hooks = new ServerHooks
        {
            RunSandboxTest = (request, _, _) =>
            {
                seen = request;
                return new SandboxTestResult(true, @"C:\logs", [new SandboxTestStep("install", 0, true, "install.log")], [], "");
            },
        };
        await using var client = new TestClient(new ServerOptions { Hooks = hooks });
        await client.InitializeAsync();

        var ok = await client.RequestAsync("installo/test", "{\"msi\":" + Json(msi) + ",\"properties\":{\"PFX_PASSWORD\":\"p\\\"w d\",\"EMPTY\":\"\"}}");
        Assert.True(TestClient.Result(ok).GetProperty("success").GetBoolean());
        Assert.Equal("p\"w d", seen!.Properties["PFX_PASSWORD"]);
        Assert.Equal("", seen.Properties["EMPTY"]);

        foreach (var bad in new[] { """{"lower":"x"}""", """{"A":1}""", "[]" })
        {
            seen = null;
            var response = await client.RequestAsync("installo/test", "{\"msi\":" + Json(msi) + ",\"properties\":" + bad + "}");
            Assert.Equal(-32602, response.GetProperty("error").GetProperty("code").GetInt32());
            Assert.Null(seen);
        }
    }

    [Fact]
    public async Task Test_passes_modify_and_rollback_to_the_host_and_reports_their_results()
    {
        var msi = BuildMsi("t2m", "1.0.0");
        SandboxTestRequest? seen = null;
        var hooks = new ServerHooks
        {
            RunSandboxTest = (request, _, _) =>
            {
                seen = request;
                return new SandboxTestResult(false, @"C:\logs",
                    [new SandboxTestStep("install", 0, true, "install.log"), new SandboxTestStep("rollback", 1603, true, "rollback.log")], [], "")
                {
                    Modify = new SandboxTestModify(["Docs"], [], ["file:C:\\P\\readme.txt"], []),
                    Rollback = new SandboxTestRollback(false, ["file:C:\\P\\left.dll"]),
                };
            },
        };
        await using var client = new TestClient(new ServerOptions { Hooks = hooks });
        await client.InitializeAsync();

        await client.RequestAsync("installo/test", "{\"msi\":" + Json(msi) + "}");
        Assert.False(seen!.Modify);
        Assert.False(seen.Rollback);

        var response = await client.RequestAsync("installo/test", "{\"msi\":" + Json(msi) + ",\"modify\":true,\"rollback\":true}");
        Assert.True(seen.Modify);
        Assert.True(seen.Rollback);
        var result = TestClient.Result(response);
        Assert.Equal("rollback", result.GetProperty("steps")[1].GetProperty("name").GetString());
        Assert.Equal("readme.txt", Path.GetFileName(result.GetProperty("modify").GetProperty("stillPresent")[0].GetString()!.Replace('\\', '/')));
        Assert.False(result.GetProperty("rollback").GetProperty("triggered").GetBoolean());
        var codes = result.GetProperty("diagnostics").EnumerateArray().Select(d => d.GetProperty("code").GetString()).ToArray();
        Assert.Contains("INS7020", codes);
        Assert.Contains("INS7022", codes);
        Assert.Contains("INS7023", codes);
    }

    [Fact]
    public async Task A_sandbox_that_cannot_start_is_reported_with_its_reason()
    {
        var msi = BuildMsi("t3", "1.0.0");
        var hooks = new ServerHooks { RunSandboxTest = (_, _, _) => throw new InvalidOperationException("Windows Sandbox is not installed.") };
        await using var client = new TestClient(new ServerOptions { Hooks = hooks });
        await client.InitializeAsync();

        var response = await client.RequestAsync("installo/test", $$"""{"msi":{{Json(msi)}}}""");
        var error = response.GetProperty("error");
        Assert.Equal(-32010, error.GetProperty("code").GetInt32());
        Assert.Equal("Windows Sandbox is not installed.", error.GetProperty("message").GetString());
    }
}

/// <summary>Skips when the native bootstrapper stub (InstalloSetup.exe) has not been built on this machine.</summary>
public sealed class BootstrapperFactAttribute : FactAttribute
{
    /// <summary>Sets <see cref="FactAttribute.Skip"/> when the x64 stub is missing.</summary>
    public BootstrapperFactAttribute()
    {
        if (Installo.Core.Bundle.BootstrapperLocator.Find("x64") is null)
        {
            Skip = "The bootstrapper is not built (run src/Native/Bootstrapper/build-native.ps1).";
        }
    }
}
