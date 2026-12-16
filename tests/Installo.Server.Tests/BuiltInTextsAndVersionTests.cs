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
