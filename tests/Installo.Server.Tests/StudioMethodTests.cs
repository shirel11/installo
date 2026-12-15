using System.Text.Json;

namespace Installo.Server.Tests;

public sealed class StudioMethodTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-srv-studio-" + Guid.NewGuid().ToString("N"));

    public StudioMethodTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Json(string text) => JsonSerializer.Serialize(text);

    [Fact]
    public async Task InspectProject_resolves_against_the_document_folder_and_keeps_null_fields()
    {
        var app = Path.Combine(_dir, "app");
        Directory.CreateDirectory(app);
        File.WriteAllText(Path.Combine(app, "App.csproj"),
            "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net8.0</TargetFramework><Product>P</Product></PropertyGroup></Project>");
        var yaml = Path.Combine(_dir, "installo.yaml");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/inspectProject",
            $$"""{"uri":{{Json(new Uri(yaml).AbsoluteUri)}},"path":"app/App.csproj"}"""));

        Assert.Equal("project", result.GetProperty("kind").GetString());
        Assert.Equal(0, result.GetProperty("main").GetInt32());
        var p = result.GetProperty("projects")[0];
        Assert.Equal("app/App.csproj", p.GetProperty("path").GetString());
        Assert.Equal("console", p.GetProperty("appKind").GetString());
        Assert.Equal("P", p.GetProperty("product").GetString());
        Assert.Equal(JsonValueKind.Null, p.GetProperty("company").ValueKind);
        Assert.Equal("app/bin/Release/net8.0/publish/", p.GetProperty("publishDir").GetString());
        Assert.False(p.GetProperty("publishDirExists").GetBoolean());
        Assert.Equal("App.exe", p.GetProperty("exeName").GetString());

        var bad = await client.RequestAsync("installo/inspectProject", """{"path":"missing.csproj"}""");
        Assert.Equal(-32602, bad.GetProperty("error").GetProperty("code").GetInt32());
        var wrong = await client.RequestAsync("installo/inspectProject", $$"""{"path":{{Json(Path.Combine(_dir, "installo.yaml"))}}}""");
        Assert.Equal(-32602, wrong.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task ScanFolder_lists_executables_icons_and_sizes()
    {
        var publish = Path.Combine(_dir, "publish");
        Directory.CreateDirectory(Path.Combine(publish, "res"));
        File.Copy(Environment.ProcessPath!, Path.Combine(publish, "tool.exe"));
        File.WriteAllText(Path.Combine(publish, "createdump.exe"), "x");
        File.WriteAllText(Path.Combine(publish, "res", "app.ico"), "ico");
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/scanFolder", $$"""{"folder":{{Json(publish)}}}"""));

        Assert.True(result.GetProperty("exists").GetBoolean());
        Assert.Equal(3, result.GetProperty("fileCount").GetInt32());
        Assert.True(result.GetProperty("totalBytes").GetInt64() > 0);
        var exe = Assert.Single(result.GetProperty("executables").EnumerateArray());
        Assert.Equal("tool.exe", exe.GetProperty("path").GetString());
        Assert.True(exe.TryGetProperty("hasIcon", out _));
        Assert.Equal(["res/app.ico"], result.GetProperty("icons").EnumerateArray().Select(e => e.GetString()));

        var missing = TestClient.Result(await client.RequestAsync("installo/scanFolder", $$"""{"folder":{{Json(Path.Combine(_dir, "nope"))}}}"""));
        Assert.False(missing.GetProperty("exists").GetBoolean());
        Assert.Equal(0, missing.GetProperty("executables").GetArrayLength());
    }

    [Fact]
    public async Task ResolveFiles_applies_source_and_excludes_like_the_build()
    {
        var payload = Path.Combine(_dir, "payload");
        Directory.CreateDirectory(Path.Combine(payload, "sub"));
        File.WriteAllText(Path.Combine(payload, "a.txt"), "12345");
        File.WriteAllText(Path.Combine(payload, "a.pdb"), "x");
        File.WriteAllText(Path.Combine(payload, "sub", "b.txt"), "1");
        var uri = new Uri(Path.Combine(_dir, "installo.yaml")).AbsoluteUri;
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/resolveFiles",
            $$"""{"uri":{{Json(uri)}},"source":"payload","exclude":["*.pdb"]}"""));

        Assert.Equal(2, result.GetProperty("total").GetInt32());
        var files = result.GetProperty("files").EnumerateArray().ToList();
        Assert.Equal(["a.txt", "sub/b.txt"], files.Select(f => f.GetProperty("path").GetString()));
        Assert.Equal(5, files[0].GetProperty("size").GetInt64());

        var none = TestClient.Result(await client.RequestAsync("installo/resolveFiles", $$"""{"uri":{{Json(uri)}},"source":"nothing-here"}"""));
        Assert.Equal(0, none.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ReadImage_returns_icons_next_to_the_project_and_null_for_other_files()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "res"));
        byte[] ico = [0, 0, 1, 0, 1, 0];
        File.WriteAllBytes(Path.Combine(_dir, "res", "app.ico"), ico);
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "x");
        var uri = new Uri(Path.Combine(_dir, "installo.yaml")).AbsoluteUri;
        await using var client = new TestClient();
        await client.InitializeAsync();

        var image = TestClient.Result(await client.RequestAsync("installo/readImage", $$"""{"uri":{{Json(uri)}},"path":"res/app.ico"}"""));
        Assert.Equal("image/x-icon", image.GetProperty("mimeType").GetString());
        Assert.Equal(ico, Convert.FromBase64String(image.GetProperty("data").GetString()!));

        foreach (var path in new[] { "notes.txt", "res/missing.png" })
        {
            var none = TestClient.Result(await client.RequestAsync("installo/readImage", $$"""{"uri":{{Json(uri)}},"path":"{{path}}"}"""));
            Assert.Equal(System.Text.Json.JsonValueKind.Null, none.ValueKind);
        }
    }

    [Fact]
    public async Task HashFile_returns_sha256_and_size_and_rejects_a_missing_file()
    {
        byte[] bytes = [1, 2, 3, 4, 5];
        File.WriteAllBytes(Path.Combine(_dir, "payload.bin"), bytes);
        var uri = new Uri(Path.Combine(_dir, "installo.yaml")).AbsoluteUri;
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/hashFile", $$"""{"uri":{{Json(uri)}},"path":"payload.bin"}"""));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), result.GetProperty("sha256").GetString());
        Assert.Equal(5, result.GetProperty("size").GetInt64());

        var missing = await client.RequestAsync("installo/hashFile", $$"""{"uri":{{Json(uri)}},"path":"nope.bin"}""");
        Assert.Equal(-32602, missing.GetProperty("error").GetProperty("code").GetInt32());
    }
}
