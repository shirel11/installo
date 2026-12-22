using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Import;
using Installo.Core.Msi;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Import;

/// <summary>Round trip of a small per-user package with features, and the failure paths of the MSI importer.</summary>
public sealed class MsiImportTests : IDisposable
{
    private const string Yaml = """
        schemaVersion: 1
        product:
          name: Tiny
          manufacturer: Test Co
          version: 1.2.3
          upgradeCode: 5C1E9A70-2B44-4F0E-8B7D-0A1B2C3D4E5F
        platform: x86
        scope: perUser
        features:
          - id: Core
            required: true
          - id: Extras
        files:
          - source: app/
            feature: Core
          - source: extra/
            target: extra
            feature: Extras
        """;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "installo-import-" + Guid.NewGuid().ToString("N"));

    public MsiImportTests() => Directory.CreateDirectory(_root);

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

    private string BuildTiny()
    {
        var project = Path.Combine(_root, "proj");
        Directory.CreateDirectory(Path.Combine(project, "app"));
        Directory.CreateDirectory(Path.Combine(project, "extra"));
        File.WriteAllText(Path.Combine(project, "app", "main.txt"), "main content");
        File.WriteAllBytes(Path.Combine(project, "extra", "data.bin"), Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray());
        return Build(Yaml, Path.Combine(project, "installo.yaml"), "tiny.msi");
    }

    private string Build(string yaml, string yamlPath, string name)
    {
        var parsed = ProjectParser.Parse(yaml, yamlPath);
        Assert.False(parsed.HasErrors, string.Join("\n", parsed.Diagnostics));
        var msi = Path.Combine(_root, "out", name);
        var built = MsiBuilder.Build(parsed.Project!, new BuildOptions(msi, Path.Combine(_root, "obj-" + name)));
        Assert.True(built.Success, string.Join("\n", built.Diagnostics));
        return msi;
    }

    private static List<string> Rows(string msi, string table, params string[] columns)
    {
        using var db = MsiDatabase.OpenReadOnly(msi);
        return db.ReadRows(table, columns).Select(r => string.Join("|", r)).Order(StringComparer.Ordinal).ToList();
    }

    [Fact]
    public void FeaturesFilesAndScopeSurviveImportAndRebuild()
    {
        var original = BuildTiny();
        var imported = Path.Combine(_root, "imported");

        var result = MsiImporter.Import(original, new MsiImportOptions(imported));

        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var again = Build(result.Yaml, Path.Combine(imported, "installo.yaml"), "again.msi");
        foreach (var (table, columns) in new (string, string[])[]
        {
            ("Feature", ["Feature", "Level"]),
            ("File", ["FileName", "FileSize"]),
        })
        {
            Assert.Equal(Rows(original, table, columns), Rows(again, table, columns));
        }

        var extracted = Directory.GetFiles(Path.Combine(imported, "extracted"), "data.bin", SearchOption.AllDirectories);
        Assert.Equal(File.ReadAllBytes(Path.Combine(_root, "proj", "extra", "data.bin")), File.ReadAllBytes(Assert.Single(extracted)));
        var project = ProjectParser.Parse(result.Yaml, Path.Combine(imported, "installo.yaml")).Project!;
        Assert.Equal(Installo.Core.Model.InstallScope.PerUser, project.Scope);
        Assert.Equal(Installo.Core.Model.Platform.X86, project.Platform);
    }

    [Fact]
    public void ImportingTwiceGivesTheSameYaml()
    {
        var msi = BuildTiny();

        var first = MsiImporter.Import(msi, new MsiImportOptions(Path.Combine(_root, "one")));
        var second = MsiImporter.Import(msi, new MsiImportOptions(Path.Combine(_root, "two")));

        Assert.Equal(first.Yaml, second.Yaml);
    }

    [Fact]
    public void AFileThatIsNotAnMsiIsReportedNotThrown()
    {
        var bad = Path.Combine(_root, "bad.msi");
        File.WriteAllText(bad, "plain text");

        var result = MsiImporter.Import(bad, new MsiImportOptions(Path.Combine(_root, "x")));

        Assert.False(result.Success);
        Assert.Null(result.Project);
        Assert.Empty(result.Yaml);
        Assert.Contains(result.Diagnostics, d => d.Code == ImportCodes.MsiReadFailed && d.Severity == Severity.Error);
    }
}
