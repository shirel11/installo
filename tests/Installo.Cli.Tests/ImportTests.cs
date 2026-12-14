using Installo.Cli;

namespace Installo.Cli.Tests;

public sealed class ImportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-import-cli-" + Guid.NewGuid().ToString("N"));

    public ImportTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    private const string Wxs = """
        <Wix xmlns="http://wixtoolset.org/schemas/v4/wxs">
          <Package Name="Cli Demo" Manufacturer="Acme" Version="1.0.0" UpgradeCode="3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21">
            <StandardDirectory Id="ProgramFiles64Folder"><Directory Id="INSTALLFOLDER" Name="Demo" /></StandardDirectory>
            <Feature Id="Main" Level="1"><Component Directory="INSTALLFOLDER"><File Source="demo.exe" /></Component></Feature>
          </Package>
        </Wix>
        """;

    [Fact]
    public async Task ImportWix_writes_yaml_and_report_that_lint_accepts()
    {
        var wxs = Path.Combine(_dir, "Package.wxs");
        File.WriteAllText(wxs, Wxs);
        File.WriteAllText(Path.Combine(_dir, "demo.exe"), "x");
        var yaml = Path.Combine(_dir, "out", "installo.yaml");

        var r = await Run("import", "wix", wxs, "-o", yaml);

        Assert.Equal(0, r.Code);
        Assert.True(File.Exists(yaml));
        Assert.True(File.Exists(Path.Combine(_dir, "out", "import-report.md")));
        Assert.Contains("upgradeCode: 3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21", File.ReadAllText(yaml));
        var lint = await Run("lint", yaml);
        Assert.DoesNotContain(": error ", lint.Out);
    }

    [Fact]
    public async Task Import_rejects_bad_usage_and_missing_input()
    {
        Assert.Equal(1, (await Run("import")).Code);
        Assert.Equal(1, (await Run("import", "zip", "x")).Code);
        var missing = await Run("import", "msi", Path.Combine(_dir, "none.msi"));
        Assert.Equal(1, missing.Code);
        Assert.Contains("not found", missing.Err);
    }
}
