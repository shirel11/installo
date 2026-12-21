using System.Text.Json;

namespace Installo.Server.Tests;

/// <summary><c>installo/builtinTexts</c> and <c>installo/detectVersion</c>.</summary>
public sealed class BuiltInTextsAndVersionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-srv-bt-" + Guid.NewGuid().ToString("N"));

    public BuiltInTextsAndVersionTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task BuiltinTexts_lists_every_screen_text_with_its_shipped_value_per_language()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/builtinTexts", """{"languages":["en","he"]}"""));
        var groups = result.GetProperty("groups").EnumerateArray().ToList();
        Assert.Contains(groups, g => g.GetProperty("id").GetString() == "welcome");
        var all = groups.SelectMany(g => g.GetProperty("texts").EnumerateArray()).ToList();
        var title = all.Single(t => t.GetProperty("key").GetString() == "Eui.WelcomeTitle");
        Assert.Equal("Welcome to %PRODUCT% Setup", title.GetProperty("texts").GetProperty("en").GetString());
        Assert.Contains("%PRODUCT%", title.GetProperty("texts").GetProperty("he").GetString());
        Assert.Equal(["en", "he"], title.GetProperty("texts").EnumerateObject().Select(o => o.Name).Order().ToArray());
        Assert.Equal(["en", "he"], result.GetProperty("languages").EnumerateArray().Select(l => l.GetProperty("culture").GetString()!).ToArray());
    }

    [Fact]
    public async Task A_failed_build_reports_no_output_path_and_a_version_from_the_program_is_used_in_the_file_name()
    {
        var publish = Path.Combine(_dir, "publish");
        Directory.CreateDirectory(publish);
        File.WriteAllText(Path.Combine(publish, "Mill.exe"), "apphost without a version resource");
        var yaml = Path.Combine(_dir, "installo.yaml");
        File.WriteAllText(yaml, """
            schemaVersion: 1
            product:
              name: 3-Axis Mill Controller
              manufacturer: Contoso
              version: from-assembly
              upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F71
            platform: x64
            ui:
              style: classic
            files:
              - source: publish
            """.Replace("\r\n", "\n") + "\n");
        await using var client = new TestClient();
        await client.InitializeAsync();
        string Request() => $$"""{"path":{{JsonSerializer.Serialize(yaml)}},"noValidate":true,"noOutputs":true,"noSign":true}""";

        var failed = TestClient.Result(await client.RequestAsync("installo/build", Request()));
        Assert.False(failed.GetProperty("success").GetBoolean());
        Assert.False(failed.TryGetProperty("msiPath", out var msi) && msi.ValueKind == JsonValueKind.String);
        Assert.False(failed.TryGetProperty("bundlePath", out var bundle) && bundle.ValueKind == JsonValueKind.String);
        Assert.Empty(failed.GetProperty("outputs").EnumerateArray());
        Assert.Contains(failed.GetProperty("diagnostics").EnumerateArray(), d => d.GetProperty("code").GetString() == "INS3007");

        // A dll next to the apphost carries the real version: the build uses it for the name and the package.
        File.Copy(typeof(Installo.Core.Pipeline.BuildPipeline).Assembly.Location, Path.Combine(publish, "Mill.dll"));
        var expected = Installo.Core.Ids.MsiVersion.Parse(Installo.Core.Detect.ExecutableVersionReader.Read(Path.Combine(publish, "Mill.exe"))!.Version);
        var built = TestClient.Result(await client.RequestAsync("installo/build", Request()));
        Assert.True(built.GetProperty("success").GetBoolean(), built.GetRawText());
        Assert.Equal($"3-Axis Mill Controller-{expected.Major}.{expected.Minor}.{expected.Build}-x64.msi", Path.GetFileName(built.GetProperty("msiPath").GetString()));
    }

    [Fact]
    public async Task ReadImage_previews_png_ico_jpg_jpeg_and_bmp()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();
        foreach (var (name, mime) in new[] { ("a.png", "image/png"), ("a.ico", "image/x-icon"), ("a.jpg", "image/jpeg"), ("a.jpeg", "image/jpeg"), ("a.bmp", "image/bmp") })
        {
            var path = Path.Combine(_dir, name);
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            var result = TestClient.Result(await client.RequestAsync("installo/readImage", $$"""{"path":{{JsonSerializer.Serialize(path)}}}"""));
            Assert.Equal(mime, result.GetProperty("mimeType").GetString());
        }
    }

    [Fact]
    public async Task DetectVersion_reads_a_real_version_and_reports_none_for_a_file_without_one()
    {
        var withVersion = typeof(object).Assembly.Location;
        var without = Path.Combine(_dir, "plain.exe");
        File.WriteAllText(without, "not a program");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var found = TestClient.Result(await client.RequestAsync("installo/detectVersion", $$"""{"path":{{JsonSerializer.Serialize(withVersion)}}}"""));
        Assert.NotNull(found.GetProperty("version").GetString());
        Assert.NotEqual("0.0.0.0", found.GetProperty("version").GetString());

        var none = TestClient.Result(await client.RequestAsync("installo/detectVersion", $$"""{"path":{{JsonSerializer.Serialize(without)}}}"""));
        Assert.True(none.GetProperty("exists").GetBoolean());
        Assert.Equal(JsonValueKind.Null, none.GetProperty("version").ValueKind);
    }
}
