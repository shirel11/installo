using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Installo.Core.Patching;
using Installo.Core.Pipeline;
using Installo.Core.Tests.Patching;
using Installo.Core.Transforms;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Pipeline;

/// <summary>YAML <c>module:</c>, <c>transforms:</c> and <c>patch:</c> built by the pipeline (nothing is installed).</summary>
public sealed class AdminYamlTests(ITestOutputHelper output) : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-admin-yaml-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_dir, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content.Replace("\r\n", "\n"));
        return path;
    }

    private BuildPipelineResult Run(string yaml, bool validate = true)
    {
        var result = BuildPipeline.Run(new BuildPipelineOptions(yaml)
        {
            OutputDirectory = Path.Combine(_dir, "out"),
            IntermediateDirectory = Path.Combine(_dir, "obj"),
            Validate = validate,
            Sign = false,
            WriteOutputs = false,
        });
        foreach (var d in result.Diagnostics)
        {
            output.WriteLine(d.ToString());
        }

        return result;
    }

    private static List<string?[]> Query(string msi, string sql, int columns)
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

    [Fact]
    public void Module_yaml_builds_an_msm()
    {
        Write(@"lib\runtime.dll.txt", "runtime");
        var yaml = Write("module.yaml", """
            schemaVersion: 1
            module:
              id: AcmeRuntime
              guid: 6F1E3D2A-1B2C-4D5E-8F90-A1B2C3D4E5F6
              version: 2.1.0
              manufacturer: Acme
              exclusions:
                - id: OldRuntime.11111111-2222-3333-4444-555555555555
                  maxVersion: 1.9
            platform: x64
            files:
              - source: lib
            registry:
              - root: HKLM
                key: Software\Acme\Runtime
                name: Path
                value: '[INSTALLDIR]'
            """);
        var result = Run(yaml);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        Assert.EndsWith("AcmeRuntime-2.1.0-x64.msm", result.MsiPath);
        Assert.Equal("AcmeRuntime.6F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6", Query(result.MsiPath!, "SELECT `ModuleID` FROM `ModuleSignature`", 1).Single()[0]);
        Assert.Equal("OldRuntime.11111111_2222_3333_4444_555555555555|1.9",
            string.Join("|", Query(result.MsiPath!, "SELECT `ExcludedID`, `ExcludedMaxVersion` FROM `ModuleExclusion`", 2).Single()));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Warning && d.Code.StartsWith("ICE", StringComparison.Ordinal));
    }

    private string ProductYaml(string version, string extra = "") => $"""
        schemaVersion: 1
        product:
          name: Admin App
          manufacturer: Test Co
          version: {version}
          upgradeCode: 6F1C3F0E-5A7B-4B7A-9D43-1B2C3D4E5F61
          productCode: 0B6E2D9A-4C1F-4E8B-A2D3-9F8E7D6C5B4A
        platform: x64
        ui:
          style: classic
        features:
          - id: Core
            title: Core
          - id: Docs
            title: Documentation
        files:
          - source: app
          - source: docs
            feature: Docs
        shortcuts:
          - name: Admin App
            target: tool.txt
        registry:
          - root: HKLM
            key: Software\Test Co\Admin App
            name: Mode
            value: standard
        {extra}
        """;

    [Fact]
    public void Transforms_yaml_writes_mst_files_next_to_the_msi()
    {
        Write(@"app\tool.txt", "tool");
        Write(@"app\bin\helper.txt", "helper");
        Write(@"docs\guide.txt", "guide");
        var yaml = Write("installo.yaml", ProductYaml("1.0.0", """
            transforms:
              - name: corp
                appliesTo: family
                properties:
                  ARPNOREPAIR: "1"
                features:
                  Docs: off
                registry:
                  set:
                    - { root: HKLM, key: 'Software\Test Co\Admin App', name: Mode, value: corporate }
                    - { root: HKLM, key: 'Software\Test Co\Admin App', name: Server, value: 'https://corp.example' }
                shortcuts:
                  remove: [Admin App]
                files:
                  disable: ['bin\helper.txt']
              - name: quiet
                registry:
                  remove:
                    - { root: HKLM, key: 'Software\Test Co\Admin App', name: Mode }
            """.Replace("\n", "\n    ")));
        var result = Run(yaml);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        var corp = Path.Combine(_dir, "out", "corp.mst");
        Assert.Contains(corp, result.OutputFiles);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code.StartsWith("ICE", StringComparison.Ordinal) && d.Severity != Severity.Info);

        var work = Path.Combine(_dir, "apply");
        Directory.CreateDirectory(work);
        var applied = TransformInspector.ApplyToCopy(result.MsiPath!, corp, work);
        Assert.Equal("1", Query(applied, "SELECT `Value` FROM `Property` WHERE `Property` = 'ARPNOREPAIR'", 1).Single()[0]);
        Assert.Equal("0", Query(applied, "SELECT `Level` FROM `Feature` WHERE `Feature` = 'Docs'", 1).Single()[0]);
        var registry = Query(applied, "SELECT `Name`, `Value` FROM `Registry`", 2).ToDictionary(r => r[0] ?? "", r => r[1]);
        Assert.Equal("corporate", registry["Mode"]);
        Assert.Equal("https://corp.example", registry["Server"]);
        Assert.Empty(Query(applied, "SELECT `Shortcut` FROM `Shortcut`", 1));
        Assert.Contains(Query(applied, "SELECT `Condition` FROM `Component`", 1), c => c[0] == "0");
        Assert.False(TransformInspector.ReadInfo(corp).ChecksProductCode);

        Directory.CreateDirectory(Path.Combine(_dir, "apply2"));
        var quiet = TransformInspector.ApplyToCopy(result.MsiPath!, Path.Combine(_dir, "out", "quiet.mst"), Path.Combine(_dir, "apply2"));
        Assert.DoesNotContain(Query(quiet, "SELECT `Name` FROM `Registry`", 1), r => r[0] == "Mode");
    }

    [Fact]
    public void Transform_edits_that_match_nothing_fail_the_build()
    {
        Write(@"app\tool.txt", "tool");
        Write(@"docs\guide.txt", "guide");
        var yaml = Write("installo.yaml", ProductYaml("1.0.0", """
            transforms:
              - name: wrong
                shortcuts:
                  remove: [Nope]
                files:
                  disable: [missing.txt]
                registry:
                  remove:
                    - { root: HKCU, key: 'Software\Nope' }
            """.Replace("\n", "\n    ")));
        var result = Run(yaml, validate: false);
        Assert.False(result.Succeeded);
        var codes = result.Diagnostics.Select(d => d.Code).ToList();
        Assert.Contains(TransformCodes.ShortcutNotFound, codes);
        Assert.Contains(TransformCodes.FileNotFound, codes);
        Assert.Contains(TransformCodes.RegistryValueNotFound, codes);
    }

    [PatchWizFact]
    public void Patch_yaml_builds_one_msp_for_two_baselines()
    {
        Write(@"app\tool.txt", "tool 1.0.0");
        Write(@"docs\guide.txt", "guide");
        var v100 = Run(Write("installo.yaml", ProductYaml("1.0.0")), validate: false).MsiPath!;
        Write(@"app\tool.txt", "tool 1.0.1 " + new string('x', 200));
        var v101 = Run(Write("installo.yaml", ProductYaml("1.0.1")), validate: false).MsiPath!;
        Write(@"app\tool.txt", "tool 1.1.0 " + new string('y', 400));
        var yaml = Write("installo.yaml", ProductYaml("1.1.0", """
            patch:
              baselines:
                - out/Admin App-1.0.0-x64.msi
                - out/Admin App-1.0.1-x64.msi
              family: AdminAppUpdates
              sequence: 1.1.0
              classification: Hotfix
              displayName: Admin App 1.1.0
            """.Replace("\n", "\n    ")));
        Assert.True(File.Exists(v100) && File.Exists(v101));

        var result = Run(yaml);
        Assert.True(result.Succeeded, string.Join("\n", result.Diagnostics));
        var msp = Path.ChangeExtension(result.MsiPath!, ".msp");
        Assert.Contains(msp, result.OutputFiles);

        var info = PatchInspector.Read(msp);
        Assert.Equal("Hotfix", info.Classification);
        var row = Assert.Single(info.Sequence.DistinctBy(s => s.Family));
        Assert.Equal("AdminAppUpdates", row.Family);
        Assert.Equal("1.1.0.0", row.Sequence);
        Assert.Equal("{0B6E2D9A-4C1F-4E8B-A2D3-9F8E7D6C5B4A}", info.TargetProducts.Single(), ignoreCase: true);
    }
}
