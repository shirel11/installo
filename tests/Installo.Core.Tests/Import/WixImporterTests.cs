using Installo.Core.Diagnostics;
using Installo.Core.Import;
using Installo.Core.Import.Wix;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Import;

/// <summary>Imports realistic WiX sources (v3 and v4 styles) and checks the YAML and the report.</summary>
public sealed class WixImporterTests : IDisposable
{
    private readonly string _out = Path.Combine(Path.GetTempPath(), "installo-wix-import-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_out, true);
        }
        catch (IOException)
        {
        }
    }

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Import", "Fixtures", name);

    private ImportResult Import(string fixture, Dictionary<string, string>? defines = null)
    {
        Directory.CreateDirectory(_out);
        var result = WixImporter.Import(Fixture(fixture), new WixImportOptions(_out, defines));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var parsed = ProjectParser.Parse(result.Yaml, Path.Combine(_out, "installo.yaml"));
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        return result;
    }

    [Fact]
    public void WpfAppV3KeepsIdentityShortcutsAndRegistry()
    {
        var r = Import("wpf-v3");
        Assert.Contains("upgradeCode: 6A1F0C52-7B38-4D5E-9E41-3C2B8D7A9F10", r.Yaml);
        Assert.Contains("name: Contoso Notes", r.Yaml);
        Assert.Contains("installDir: \"[ProgramFiles]\\\\Contoso\\\\Notes\"", r.Yaml);
        Assert.Contains("location: startMenu", r.Yaml);
        Assert.Contains("location: desktop", r.Yaml);
        Assert.Contains("name: InstallPath", r.Yaml);
        Assert.Contains("type: dword", r.Yaml);
        Assert.Contains("name: NOTES_HOME", r.Yaml);
        Assert.Contains("helpUrl: https://contoso.example/notes/help", r.Yaml);
        Assert.Contains("target: plugins", r.Yaml);
        Assert.Contains("style: classic", r.Yaml);
        Assert.DoesNotContain("StartMenu\n", r.Yaml);
        Assert.Contains("publish/Notes/", r.Yaml);
        Assert.Contains("bind path", r.Report);
        Assert.DoesNotContain("is renamed on install", r.Report);
        Assert.Contains("## Mapped cleanly", r.Report);
        Assert.Matches(@"Product\.wxs:\d+", r.Report);
    }

    [Fact]
    public void ServiceV4MapsServiceFirewallUrlPermissionAndXmlEdit()
    {
        var r = Import("service-v4");
        Assert.Contains("name: FabrikamAgent", r.Yaml);
        Assert.Contains("start: delayedAuto", r.Yaml);
        Assert.Contains("executable: Agent.exe", r.Yaml);
        Assert.Contains("firewall:", r.Yaml);
        Assert.Contains("port: \"8080\"", r.Yaml);
        Assert.Contains("urlReservations:", r.Yaml);
        Assert.Contains("http://+:8080/agent/", r.Yaml);
        Assert.Contains("configEdits:", r.Yaml);
        Assert.Contains("/Logging/LogLevel/@Default", r.Yaml);
        Assert.Contains("Users: [genericRead, genericWrite, delete]", r.Yaml);
        Assert.Contains("allowSameVersionUpgrade: true", r.Yaml);
        Assert.Contains("installDir: \"[ProgramFiles]\\\\[Manufacturer]\\\\Agent\"", r.Yaml);
        Assert.Contains("recovery", r.Report);
    }

    [Fact]
    public void HeatHarvestedComponentsCollapseIntoOneFolderSource()
    {
        var r = Import("heat");
        var sources = r.Yaml.Split('\n').Count(l => l.StartsWith("  - source:", StringComparison.Ordinal));
        Assert.True(sources <= 3, $"expected a few folder sources, got {sources}");
        Assert.Contains("collapsed", r.Report);
        Assert.Contains("HarvestDir", r.Report);
    }

    [Fact]
    public void HeatHarvestWithDefinedFolderIsResolved()
    {
        var harvest = Path.Combine(_out, "harvest");
        Directory.CreateDirectory(Path.Combine(harvest, "assets"));
        Directory.CreateDirectory(Path.Combine(harvest, "lib"));
        for (var i = 1; i <= 20; i++)
        {
            File.WriteAllText(Path.Combine(harvest, $"a{i}.dll"), "x");
            File.WriteAllText(Path.Combine(harvest, "assets", $"b{i}.png"), "x");
        }

        for (var i = 1; i <= 10; i++)
        {
            File.WriteAllText(Path.Combine(harvest, "lib", $"c{i}.dll"), "x");
        }

        var r = Import("heat", new Dictionary<string, string> { ["HarvestDir"] = harvest });
        Assert.DoesNotContain("$(var.HarvestDir)", r.Yaml);
        Assert.True(r.Yaml.Split('\n').Count(l => l.StartsWith("  - source:", StringComparison.Ordinal)) <= 3);
    }

    [Fact]
    public void IncludesAndDefinesAreResolvedAndMissingVariablesWarn()
    {
        var r = Import("includes");
        Assert.Contains("name: Tiny Tool", r.Yaml);
        Assert.Contains("manufacturer: Northwind", r.Yaml);
        Assert.Contains("version: 2.0.0", r.Yaml);
        Assert.Contains("upgradeCode: 5C9A7E31-2B64-4D18-B3F0-8A1E6D4C7B52", r.Yaml);
        Assert.Contains("scope: perUser", r.Yaml);
        Assert.DoesNotContain("DEBUGMODE", r.Yaml);
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.UnresolvedVariable && d.Message.Contains("Missing"));
    }

    [Fact]
    public void BundleExePackagesBecomePrerequisites()
    {
        var r = Import("bundle-v4");
        Assert.Contains("- dotnet-desktop-8", r.Yaml);
        Assert.Contains("id: vcredist-2015-2022", r.Yaml);
        Assert.Contains("optional: true", r.Yaml);
        Assert.Contains("name: Litware Legacy Driver", r.Yaml);
        Assert.Contains("detect", r.Report);
        Assert.Contains("MsiPackage", r.Report);
    }

    [Fact]
    public void CustomActionsAreOnlyReportedWithSuggestions()
    {
        var r = Import("customactions");
        Assert.DoesNotContain("customActions", r.Yaml);
        Assert.Contains("OpenPort", r.Report);
        Assert.Contains("Use 'firewall:'", r.Report);
        Assert.Contains("InitData", r.Report);
        Assert.Contains("SetUp", r.Report);
        Assert.Contains("Launch condition", r.Report, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"Product\.wxs:7", r.Report);
    }

    [Fact]
    public void MissingSourceIsAnError()
    {
        var r = WixImporter.Import(Path.Combine(_out, "nope.wxs"));
        Assert.False(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.SourceNotFound);
    }

    [Fact]
    public void YamlWriterQuotesRiskyScalars()
    {
        var r = Import("wpf-v3");
        Assert.Contains("value: \"0\"", r.Yaml);
    }
}
