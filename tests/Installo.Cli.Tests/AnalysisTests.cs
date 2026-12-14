using System.Text;
using System.Text.Json;

namespace Installo.Cli.Tests;

public sealed class AnalysisTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-analysis-" + Guid.NewGuid().ToString("N"));

    public AnalysisTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    private string WriteLog(string name, string body)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllBytes(path, [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(body)]);
        return path;
    }

    private const string Failed = """
        Action start 10:00:05: StartServices.
        Error 1920. Service 'Acme' (Acme) failed to start. Verify that you have sufficient privileges to start system services.
        Action ended 10:00:12: StartServices. Return value 3.
        MSI (s) (C0:D4) [10:00:15:600]: MainEngineThread is returning 1603
        """;

    [Fact]
    public async Task Log_failure_prints_summary_and_exits_1()
    {
        var r = await Run("log", WriteLog("f.log", Failed));
        Assert.Equal(1, r.Code);
        Assert.Contains("Failed in: StartServices", r.Out);
        Assert.Contains("Service failed to start", r.Out);
        Assert.Contains("Full details: run with --verbose", r.Out);
    }

    [Fact]
    public async Task Log_success_exits_0_and_json_is_valid()
    {
        var path = WriteLog("ok.log", "MSI (s) (C0:D4) [10:00:15:600]: MainEngineThread is returning 0\n");
        var r = await Run("log", path, "--format", "json");
        Assert.Equal(0, r.Code);
        using var doc = JsonDocument.Parse(r.Out);
        Assert.Equal("Succeeded", doc.RootElement.GetProperty("Outcome").GetString());
    }

    [Fact]
    public async Task Log_missing_file_is_a_usage_error()
    {
        var r = await Run("log", Path.Combine(_dir, "nope.log"));
        Assert.Equal(1, r.Code);
        Assert.Contains("file not found", r.Err);
    }

    [Fact]
    public async Task Doctor_unknown_product_exits_1_with_json()
    {
        var r = await Run("doctor", "{00000000-1111-2222-3333-444444444444}", "--format", "json");
        Assert.Equal(1, r.Code);
        using var doc = JsonDocument.Parse(r.Out);
        Assert.False(doc.RootElement.GetProperty("Found").GetBoolean());
    }

    [Fact]
    public async Task Doctor_text_says_not_installed()
    {
        var r = await Run("doctor", "{00000000-1111-2222-3333-444444444444}");
        Assert.Equal(1, r.Code);
        Assert.Contains("Not installed", r.Out);
    }

    private async Task<string> BuildMsi()
    {
        var project = Path.Combine(_dir, "proj");
        await Run("init", "--dir", project, "--name", "Explain Demo");
        Directory.CreateDirectory(Path.Combine(project, "bin", "Release", "publish"));
        File.WriteAllText(Path.Combine(project, "bin", "Release", "publish", "App.exe"), "first");
        var msi = Path.Combine(_dir, "demo.msi");
        var build = await Run("build", project, "-o", msi, "--no-validate", "--no-outputs", "--no-sign");
        Assert.True(build.Code == 0, build.Out + build.Err);
        return msi;
    }

    [Fact]
    public async Task Explain_prints_a_readable_report()
    {
        var r = await Run("explain", await BuildMsi());
        Assert.Equal(0, r.Code);
        Assert.Contains("Product:       Explain Demo", r.Out);
        Assert.Contains("Installs for:", r.Out);
        Assert.Contains("Silent install:", r.Out);
        Assert.Contains("msiexec /i \"demo.msi\" /qn", r.Out);
        Assert.Contains("Signed:        no", r.Out);
    }

    [Fact]
    public async Task Explain_json_has_the_documented_shape()
    {
        var r = await Run("explain", await BuildMsi(), "--format", "json");
        Assert.Equal(0, r.Code);
        using var doc = JsonDocument.Parse(r.Out);
        var root = doc.RootElement;
        Assert.Equal("Explain Demo", root.GetProperty("ProductName").GetString());
        Assert.Equal("PerMachine", root.GetProperty("Scope").GetString());
        Assert.True(root.GetProperty("FileCount").GetInt32() >= 1);
        Assert.Equal(JsonValueKind.Array, root.GetProperty("Features").ValueKind);
        Assert.Equal(JsonValueKind.Array, root.GetProperty("CustomActions").ValueKind);
        Assert.Equal(JsonValueKind.Object, root.GetProperty("Registry").GetProperty("ByRoot").ValueKind);
        Assert.False(root.GetProperty("Signature").GetProperty("Signed").GetBoolean());
        Assert.StartsWith("msiexec /i", root.GetProperty("SilentInstall").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Explain_missing_file_is_a_usage_error()
    {
        var r = await Run("explain", Path.Combine(_dir, "nope.msi"));
        Assert.Equal(1, r.Code);
        Assert.Contains("file not found", r.Err);
    }

    [Fact]
    public async Task Explain_non_msi_is_an_error()
    {
        var bad = Path.Combine(_dir, "bad.msi");
        File.WriteAllText(bad, "hello");
        var r = await Run("explain", bad);
        Assert.Equal(1, r.Code);
        Assert.Contains("not a readable MSI", r.Err);
    }
}
