using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Patching;
using Installo.Core.Tests.Build;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Patching;

/// <summary>Fixed ProductCode (minor upgrade / patch mode) and File.Sequence numbers kept against a baseline.</summary>
public sealed class MinorUpgradeTests(ITestOutputHelper output) : BuildTestBase
{
    private static readonly Guid FixedCode = Guid.Parse("1B2C3D4E-5F60-4718-8293-A4B5C6D7E8F9");

    private string AppDir => Path.Combine(Project, "app");

    private InstalloProject Fixed(MsiVersion version) =>
        NewProject(p => p with { Product = p.Product with { Version = version, ProductCode = FixedCode } });

    private BuildResult BuildV(MsiVersion version, string name, string? baseline = null)
    {
        var output = Path.Combine(Root, "out", name);
        var result = MsiBuilder.Build(Fixed(version), new BuildOptions(output, Path.Combine(Root, "obj")) { BaselineMsi = baseline });
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result;
    }

    private static Dictionary<string, int> Sequences(string msi) =>
        Query(msi, "SELECT `File`, `Sequence` FROM `File`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));

    /// <summary>v1, then a changed readme.txt and a new file that sorts before every existing file.</summary>
    private (string V1, string V2) BuildPair()
    {
        var v1 = BuildV(new MsiVersion(1, 0, 0), "v1.msi").OutputPath!;
        File.WriteAllText(Path.Combine(AppDir, "readme.txt"), "hello, this is the updated text " + new string('x', 500));
        File.WriteAllText(Path.Combine(AppDir, "aaa-new.txt"), "a brand new file");
        var v2 = BuildV(new MsiVersion(1, 0, 1), "v2.msi", baseline: v1).OutputPath!;
        return (v1, v2);
    }

    [Fact]
    public void Fixed_ProductCode_is_written_and_major_upgrade_rows_are_left_out()
    {
        var v1 = BuildV(new MsiVersion(1, 0, 0), "v1.msi").OutputPath!;
        Assert.Equal("{" + FixedCode.ToString().ToUpperInvariant() + "}", Properties(v1)["ProductCode"]);
        Assert.DoesNotContain("RemoveExistingProducts", Rowsets(v1, "InstallExecuteSequence", "Action"));
        Assert.False(MsiHasTable(v1, "Upgrade"));
    }

    [Fact]
    public void Auto_ProductCode_still_changes_per_version_and_keeps_the_major_upgrade()
    {
        var v1 = BuildOk(NewProject(p => p with { Product = p.Product with { Version = new MsiVersion(1, 0, 0) } }), "a1.msi").OutputPath!;
        var v2 = BuildOk(NewProject(p => p with { Product = p.Product with { Version = new MsiVersion(1, 0, 1) } }), "a2.msi").OutputPath!;
        Assert.NotEqual(Properties(v1)["ProductCode"], Properties(v2)["ProductCode"]);
        Assert.Contains("RemoveExistingProducts", Rowsets(v1, "InstallExecuteSequence", "Action"));
    }

    [Fact]
    public void Baseline_keeps_existing_sequences_and_appends_new_files()
    {
        var (v1, v2) = BuildPair();
        var before = Sequences(v1);
        var after = Sequences(v2);

        foreach (var (key, sequence) in before)
        {
            Assert.Equal(sequence, after[key]);
        }

        var added = after.Where(kv => !before.ContainsKey(kv.Key)).ToList();
        var newFile = Assert.Single(added);
        Assert.Equal(before.Values.Max() + 1, newFile.Value);
        Assert.Equal(after.Values.Max().ToString(), Query(v2, "SELECT `LastSequence` FROM `Media`", 1).Single()[0]);

        // The patch guard agrees: nothing was renumbered and the new file comes last.
        Assert.DoesNotContain(PatchGuard.Check(v1, v2), d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Without_a_baseline_the_order_is_the_deterministic_one_and_renumbers()
    {
        var v1 = BuildV(new MsiVersion(1, 0, 0), "v1.msi").OutputPath!;
        File.WriteAllText(Path.Combine(AppDir, "aaa-new.txt"), "a brand new file");
        var v2 = BuildV(new MsiVersion(1, 0, 1), "v2.msi").OutputPath!;
        var after = Sequences(v2);
        Assert.Equal(Enumerable.Range(1, after.Count), after.Values.Order());
        Assert.Contains(PatchCodes.ExistingFileSequence, PatchGuard.Check(v1, v2).Select(d => d.Code));
    }

    [Fact]
    public void Component_guids_stay_the_same_between_versions()
    {
        var (v1, v2) = BuildPair();
        var guids1 = Query(v1, "SELECT `Component`, `ComponentId` FROM `Component`", 2).ToDictionary(r => r[0]!, r => r[1]!);
        var guids2 = Query(v2, "SELECT `Component`, `ComponentId` FROM `Component`", 2).ToDictionary(r => r[0]!, r => r[1]!);
        foreach (var (id, guid) in guids1)
        {
            Assert.Equal(guid, guids2[id]);
        }

        Assert.True(guids2.Count > guids1.Count);
    }

    [Fact]
    public void An_unreadable_baseline_warns_and_falls_back_to_plain_numbers()
    {
        var result = MsiBuilder.Build(Fixed(new MsiVersion(1, 0, 0)),
            new BuildOptions(Path.Combine(Root, "out", "x.msi"), Path.Combine(Root, "obj")) { BaselineMsi = Path.Combine(Root, "missing.msi") });
        Assert.True(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == MinorUpgradeCodes.BaselineUnreadable && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Fixed_ProductCode_lints_contradictions()
    {
        var result = MsiBuilder.Build(
            NewProject(p => p with { Product = p.Product with { ProductCode = FixedCode }, Upgrade = new UpgradeSpec(AllowSameVersionUpgrade: true) }),
            new BuildOptions(Path.Combine(Root, "out", "c.msi"), Path.Combine(Root, "obj")));
        Assert.Contains(result.Diagnostics, d => d.Code == MinorUpgradeCodes.FixedProductCodeConflict && d.Severity == Severity.Warning);
        Assert.Contains(result.Diagnostics, d => d.Code == MinorUpgradeCodes.FixedProductCodeNoBaseline);
    }

    [Fact]
    public void Upgrade_guard_expects_the_same_ProductCode_and_flags_removed_components_and_renamed_msi()
    {
        var (v1, v2) = BuildPair();
        var ok = UpgradeGuard.Compare(v1, v2, minorUpgrade: true);
        Assert.DoesNotContain(ok, d => d.Code == UpgradeCodes.ProductCodeUnchanged);
        Assert.Contains(ok, d => d.Code == UpgradeCodes.MsiFileNameChanged);
        Assert.Contains(UpgradeCodes.ProductCodeUnchanged, UpgradeGuard.Compare(v1, v2).Select(d => d.Code));

        // v3 loses a file, so one component disappears.
        File.Delete(Path.Combine(AppDir, "data", "deep", "inner.txt"));
        var v3 = BuildV(new MsiVersion(1, 0, 2), "v3.msi", baseline: v2).OutputPath!;
        Assert.Contains(UpgradeGuard.Compare(v2, v3, minorUpgrade: true), d => d.Code == UpgradeCodes.ComponentRemovedSameProduct && d.Severity == Severity.Error);
        // Gaps are fine: the remaining files keep their numbers.
        var kept = Sequences(v3);
        foreach (var (key, sequence) in kept)
        {
            Assert.Equal(Sequences(v2)[key], sequence);
        }
    }

    [Fact]
    public void Yaml_productCode_accepts_auto_and_guids_and_rejects_bad_values()
    {
        string Yaml(string line) => $"""
            schemaVersion: 1
            product:
              name: A
              manufacturer: B
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
              {line}
            files:
              - source: app
            """;

        Assert.Null(ProjectParser.Parse(Yaml("productCode: auto"), "p.yaml").Project!.Product.ProductCode);
        Assert.Null(ProjectParser.Parse(Yaml("description: x"), "p.yaml").Project!.Product.ProductCode);
        Assert.Equal(FixedCode, ProjectParser.Parse(Yaml("productCode: 1B2C3D4E-5F60-4718-8293-A4B5C6D7E8F9"), "p.yaml").Project!.Product.ProductCode);
        Assert.Contains(ProjectParser.Parse(Yaml("productCode: nope"), "p.yaml").Diagnostics, d => d.Severity == Severity.Error);
        Assert.Contains(ProjectParser.Parse(Yaml("productCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93"), "p.yaml").Diagnostics,
            d => d.Code == MinorUpgradeCodes.ProductCodeIsUpgradeCode);
    }

    [PatchWizFact]
    public void Patch_is_created_without_align_flag_when_both_builds_share_the_ProductCode()
    {
        var (v1, v2) = BuildPair();
        Assert.Equal(Properties(v1)["ProductCode"], Properties(v2)["ProductCode"]);

        var msp = Path.Combine(Root, "out", "update.msp");
        var result = PatchBuilder.Create(new PatchRequest(v1, v2, msp) { DisplayName = "Test App 1.0.1 update" });
        foreach (var d in result.Diagnostics)
        {
            output.WriteLine(d.ToString());
        }

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == PatchCodes.ProductCodeAligned);

        var info = PatchInspector.Read(msp);
        Assert.Equal(Properties(v1)["ProductCode"], info.TargetProducts.Single(), ignoreCase: true);
        var validation = PatchValidator.Validate(v1, msp, v2);
        Assert.DoesNotContain(validation, d => d.Severity == Severity.Error);
    }
}
