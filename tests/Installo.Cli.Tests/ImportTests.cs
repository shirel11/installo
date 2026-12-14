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
    public async Task ImportInno_writes_yaml_and_report_that_lint_accepts()
    {
        var iss = Path.Combine(_dir, "app.iss");
        File.WriteAllText(iss, "[Setup]\nAppId={{3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21}\nAppName=Demo\nAppVersion=1.2.3\nAppPublisher=Acme\nDefaultDirName={autopf}\\Demo\n[Files]\nSource: \"demo.exe\"; DestDir: \"{app}\"\n[Code]\nprocedure X; begin end;\n");
        File.WriteAllText(Path.Combine(_dir, "demo.exe"), "x");
        var yaml = Path.Combine(_dir, "inno-out", "installo.yaml");

        var r = await Run("import", "inno", iss, "-o", yaml);

        Assert.Equal(0, r.Code);
        Assert.Contains("upgradeCode: 3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21", File.ReadAllText(yaml));
        Assert.Contains("[Code]", File.ReadAllText(Path.Combine(_dir, "inno-out", "import-report.md")));
        var lint = await Run("lint", yaml);
        Assert.DoesNotContain(": error ", lint.Out);
    }

    [Fact]
    public async Task ImportVdproj_writes_yaml_and_report_that_lint_accepts()
    {
        var vd = Path.Combine(_dir, "Setup.vdproj");
        File.WriteAllText(vd, "\"DeployProject\"\n{\n\"Deployable\"\n{\n\"File\"\n{\n\"{1}:_F1\"\n{\n\"SourcePath\" = \"8:demo.exe\"\n\"Folder\" = \"8:_APP\"\n}\n}\n\"Folder\"\n{\n\"{3C67513D-01DD-4637-8A68-80971EB9504F}:_APP\"\n{\n\"DefaultLocation\" = \"8:[ProgramFilesFolder][Manufacturer]\\\\[ProductName]\"\n\"Name\" = \"8:#1925\"\n}\n}\n}\n\"Product\"\n{\n\"ProductName\" = \"8:Demo\"\n\"Manufacturer\" = \"8:Acme\"\n\"ProductVersion\" = \"8:1.0.0\"\n\"UpgradeCode\" = \"8:{3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21}\"\n}\n}\n");
        File.WriteAllText(Path.Combine(_dir, "demo.exe"), "x");
        var yaml = Path.Combine(_dir, "vd-out", "installo.yaml");

        var r = await Run("import", "vdproj", vd, "-o", yaml);

        Assert.Equal(0, r.Code);
        Assert.Contains("upgradeCode: 3B5D7F91-2A4C-4E6B-8D0F-1A3C5E7B9D21", File.ReadAllText(yaml));
        Assert.True(File.Exists(Path.Combine(_dir, "vd-out", "import-report.md")));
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
