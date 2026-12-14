using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Import;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Import;

/// <summary>Builds an MSI with Installo, imports it, builds the imported YAML again and compares the two packages.</summary>
public sealed class MsiRoundTripTests : IDisposable
{
    private const string Yaml = """
        schemaVersion: 1
        product:
          name: Round Trip
          manufacturer: Test Co
          version: 2.5.1
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        platform: x64
        scope: perMachine
        installDir: "[ProgramFiles64Folder]\\Test Co\\Round Trip"
        files:
          - source: app/
            exclude: ["*.pdb"]
        shortcuts:
          - name: Round Trip
            target: Tool.exe
            location: startMenu
          - name: Round Trip Desktop
            target: Tool.exe
            location: desktop
        registry:
          - root: HKLM
            key: Software\Test Co\Round Trip
            name: Channel
            value: stable
          - root: HKLM
            key: Software\Test Co\Round Trip
            name: Level
            value: "7"
            type: dword
        environment:
          - name: RT_HOME
            value: "[INSTALLDIR]"
            action: set
        services:
          - name: RoundTripSvc
            displayName: Round Trip Service
            executable: Tool.exe
            start: delayedAuto
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "installo-roundtrip-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private static List<string?[]> Rows(string msi, string sql, int columns)
    {
        using var db = MsiDatabase.OpenReadOnly(msi);
        var rows = new List<string?[]>();
        foreach (var record in db.Query(sql))
        {
            using (record)
            {
                rows.Add(Enumerable.Range(1, columns).Select(record.GetString).ToArray());
            }
        }

        return rows;
    }

    private static string Describe(string msi)
    {
        var props = Rows(msi, "SELECT `Property`, `Value` FROM `Property` WHERE `Property` = 'UpgradeCode' OR `Property` = 'ProductVersion'", 2).OrderBy(r => r[0]);
        var files = Rows(msi, "SELECT `FileName`, `FileSize`, `Component_` FROM `File`", 3).OrderBy(r => r[0]).Select(r => $"{r[0]}:{r[1]}");
        var registry = Rows(msi, "SELECT `Root`, `Key`, `Name`, `Value` FROM `Registry`", 4)
            .Where(r => r[2] is "Channel" or "Level").OrderBy(r => r[2]).Select(r => string.Join("|", r));
        var shortcuts = Rows(msi, "SELECT `Name`, `Target` FROM `Shortcut`", 2).OrderBy(r => r[0]).Select(r => $"{r[0]}->{r[1]}");
        var services = Rows(msi, "SELECT `Name`, `DisplayName`, `StartType` FROM `ServiceInstall`", 3).Select(r => string.Join("|", r));
        var env = Rows(msi, "SELECT `Name`, `Value` FROM `Environment`", 2).Select(r => string.Join("|", r));
        return string.Join("\n", props.Select(r => string.Join("=", r)).Concat(files).Concat(registry).Concat(shortcuts).Concat(services).Concat(env));
    }

    [Fact]
    public void BuiltMsiSurvivesImportAndRebuild()
    {
        var project = Path.Combine(_root, "proj");
        var app = Path.Combine(project, "app");
        Directory.CreateDirectory(Path.Combine(app, "data"));
        File.Copy(Path.Combine(Environment.SystemDirectory, "hostname.exe"), Path.Combine(app, "Tool.exe"));
        File.WriteAllText(Path.Combine(app, "readme.txt"), "hello");
        File.WriteAllText(Path.Combine(app, "debug.pdb"), "symbols");
        File.WriteAllText(Path.Combine(app, "data", "config.json"), "{}");

        var parsed = ProjectParser.Parse(Yaml, Path.Combine(project, "installo.yaml"));
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        var original = Path.Combine(_root, "out", "original.msi");
        var built = MsiBuilder.Build(parsed.Project!, new BuildOptions(original, Path.Combine(_root, "obj1")));
        Assert.True(built.Success, string.Join("\n", built.Diagnostics));

        var imported = Path.Combine(_root, "imported");
        var result = MsiImporter.Import(original, new MsiImportOptions(imported));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        Assert.Contains("UpgradeCode 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93", result.Report);
        Assert.Contains("NEVER change it", result.Yaml);
        Assert.Contains("RoundTripSvc", result.Yaml);

        var yamlPath = Path.Combine(imported, "installo.yaml");
        File.WriteAllText(yamlPath, result.Yaml);
        var reparsed = ProjectParser.Parse(result.Yaml, yamlPath);
        Assert.DoesNotContain(reparsed.Diagnostics, d => d.Severity == Severity.Error);
        Assert.True(File.Exists(Path.Combine(imported, "extracted", "data", "config.json")));
        Assert.True(File.Exists(Path.Combine(imported, "extracted", "Tool.exe")));

        var rebuilt = Path.Combine(_root, "out", "rebuilt.msi");
        var again = MsiBuilder.Build(reparsed.Project!, new BuildOptions(rebuilt, Path.Combine(_root, "obj2")));
        Assert.True(again.Success, string.Join("\n", again.Diagnostics));

        Assert.Equal(Describe(original), Describe(rebuilt));
    }

    [Fact]
    public void MissingMsiIsReportedNotThrown()
    {
        var result = MsiImporter.Import(Path.Combine(_root, "nothing.msi"), new MsiImportOptions(_root));
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.SourceNotFound);
    }
}
