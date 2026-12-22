using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Import;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build;

/// <summary><c>upgrade.replace</c>: <c>all</c> (the old product is removed first) or <c>changed</c> (installed over the old one, the old product removed afterwards).</summary>
public sealed class UpgradeReplaceTests : BuildTestBase
{
    private static readonly MsiVersion V1 = new(1, 2, 3);
    private static readonly MsiVersion V2 = new(1, 2, 4);

    private static InstalloProject Changed(InstalloProject p) => p with { Upgrade = p.Upgrade with { Replace = UpgradeReplace.Changed } };

    private static InstalloProject WithVersion(InstalloProject p, MsiVersion v) => p with { Product = p.Product with { Version = v } };

    private static Dictionary<string, int> ExecuteSequence(string msi) =>
        Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));

    // ---- model, parser, writer, schema ----

    private const string Header = """
        product:
          name: App
          manufacturer: Acme
          version: 1.0.0
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        files:
          - source: bin
        """;

    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse((Header + "\n" + extra).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    [Fact]
    public void ReplaceDefaultsToAll()
    {
        Assert.Equal(UpgradeReplace.All, new UpgradeSpec().Replace);
        Assert.Equal(UpgradeReplace.All, Parse("").Project!.Upgrade.Replace);
        Assert.Equal(UpgradeReplace.All, Parse("upgrade: { allowDowngrade: true }").Project!.Upgrade.Replace);
    }

    [Theory]
    [InlineData("all", UpgradeReplace.All)]
    [InlineData("changed", UpgradeReplace.Changed)]
    [InlineData("Changed", UpgradeReplace.Changed)]
    public void ReplaceParses(string text, UpgradeReplace expected)
    {
        var result = Parse($"upgrade: {{ replace: {text} }}");
        Assert.Empty(result.Diagnostics);
        Assert.Equal(expected, result.Project!.Upgrade.Replace);
    }

    [Fact]
    public void ReplaceWithAnUnknownValueIsAnErrorWithTheLine()
    {
        var result = Parse("upgrade:\n  replace: some");
        var error = Assert.Single(result.Diagnostics, d => d.Code == ParseCodes.InvalidEnum);
        Assert.Contains("all, changed", error.Message);
        Assert.Equal(9, error.Location!.Line);
    }

    [Fact]
    public void ReplaceSurvivesAWriteAndParseRoundTrip()
    {
        var project = Parse("upgrade: { allowSameVersionUpgrade: true, replace: changed }").Project!;
        var yaml = YamlProjectWriter.Write(project);

        Assert.Contains("replace: changed", yaml);
        var again = ProjectParser.Parse(yaml, Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));
        Assert.DoesNotContain(again.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(UpgradeReplace.Changed, again.Project!.Upgrade.Replace);
        Assert.True(again.Project.Upgrade.AllowSameVersionUpgrade);
    }

    [Fact]
    public void WriterOmitsReplaceWhenAllAndWritesTheSectionWhenOnlyReplaceIsSet()
    {
        Assert.DoesNotContain("replace:", YamlProjectWriter.Write(Parse("upgrade: { allowDowngrade: true }").Project!));
        Assert.Contains("upgrade:", YamlProjectWriter.Write(Parse("upgrade: { replace: changed }").Project!));
        Assert.DoesNotContain("upgrade:", YamlProjectWriter.Write(Parse("").Project!));
    }

    [Fact]
    public void SchemaDescribesReplaceWithBothValuesAndTheDefault()
    {
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FindUp("schema/installo.schema.json")));
        var replace = doc.RootElement.GetProperty("$defs").GetProperty("upgrade").GetProperty("properties").GetProperty("replace");

        Assert.Equal(new[] { "all", "changed" }, replace.GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("all", replace.GetProperty("default").GetString());
        Assert.False(string.IsNullOrWhiteSpace(replace.GetProperty("description").GetString()));
    }

    private static string FindUp(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException(relative);
    }

    // ---- sequences ----

    private static IReadOnlyList<Diagnostic>? Ice(string msi)
    {
        string cub;
        try
        {
            cub = Installo.Core.Validation.IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            return null; // darice.cub (Windows SDK) not found: skipped
        }

        return Installo.Core.Validation.IceValidator.Validate(msi, cub);
    }

    [Fact]
    public void ReplaceChangedPackageHasNoIceErrors()
    {
        var ice = Ice(BuildOk(NewProject(Changed)).OutputPath!);
        if (ice is not null)
        {
            Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
        }
    }

    [Fact]
    public void ReplaceAllKeepsRemoveExistingProductsBeforeInstallInitialize()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        var sequence = ExecuteSequence(msi);

        Assert.Equal(1410, sequence["RemoveExistingProducts"]);
        Assert.True(sequence["InstallValidate"] < sequence["RemoveExistingProducts"]);
        Assert.True(sequence["RemoveExistingProducts"] < sequence["InstallInitialize"]);
        Assert.False(Properties(msi).ContainsKey("INSTALLO_REPLACE_CHANGED"));
        Assert.False(Properties(msi).ContainsKey("REINSTALLMODE"));
    }

    [Fact]
    public void ReplaceChangedWritesReinstallModeSoEqualVersionFilesAreReplaced()
    {
        var props = Properties(BuildOk(NewProject(Changed)).OutputPath!);

        Assert.Equal("emus", props["REINSTALLMODE"]);
    }

    [Fact]
    public void ReplaceChangedKeepsTheFileHashOfUnversionedFiles()
    {
        // Windows Installer uses the hash to replace an unedited unversioned file and keep one the user edited.
        var msi = BuildOk(NewProject(Changed)).OutputPath!;

        Assert.NotEmpty(Query(msi, "SELECT `File_` FROM `MsiFileHash`", 1));
    }

    [Fact]
    public void ReplaceChangedSchedulesRemoveExistingProductsAfterInstallFinalize()
    {
        var msi = BuildOk(NewProject(Changed)).OutputPath!;
        var sequence = ExecuteSequence(msi);

        Assert.Equal(6601, sequence["RemoveExistingProducts"]);
        Assert.True(sequence["InstallFinalize"] < sequence["RemoveExistingProducts"]);
        Assert.Equal("1", Properties(msi)["INSTALLO_REPLACE_CHANGED"]);

        // The rest of the major upgrade is unchanged: the same Upgrade rows, the same detection and migration actions.
        var all = BuildOk(NewProject(), "all.msi").OutputPath!;
        Assert.Equal(Rowsets(all, "Upgrade", "UpgradeCode,VersionMin,VersionMax,Attributes,ActionProperty"), Rowsets(msi, "Upgrade", "UpgradeCode,VersionMin,VersionMax,Attributes,ActionProperty"));
        Assert.Equal(ExecuteSequence(all)["FindRelatedProducts"], sequence["FindRelatedProducts"]);
        Assert.Equal(ExecuteSequence(all)["MigrateFeatureStates"], sequence["MigrateFeatureStates"]);
    }

    [Fact]
    public void ReplaceChangedDoesNotChangeAnyOtherSequenceNumber()
    {
        var all = ExecuteSequence(BuildOk(NewProject(), "all.msi").OutputPath!);
        var changed = ExecuteSequence(BuildOk(NewProject(Changed), "changed.msi").OutputPath!);

        Assert.Equal(all.Where(a => a.Key != "RemoveExistingProducts").OrderBy(a => a.Key), changed.Where(a => a.Key != "RemoveExistingProducts").OrderBy(a => a.Key));
    }

    [Fact]
    public void ReplaceChangedUsesTheSameComponentGuidsInEveryVersion()
    {
        var first = BuildOk(NewProject(p => WithVersion(Changed(p), V1)), "v1.msi").OutputPath!;
        File.WriteAllText(Path.Combine(Project, "app", "readme.txt"), "a new text");
        var second = BuildOk(NewProject(p => WithVersion(Changed(p), V2)), "v2.msi").OutputPath!;

        // The old product only gives up a component when the new version no longer has it, so the GUIDs must match across versions.
        var guids1 = Rowsets(first, "Component", "Component,ComponentId,Directory_,KeyPath");
        var guids2 = Rowsets(second, "Component", "Component,ComponentId,Directory_,KeyPath");
        Assert.Equal(guids1, guids2);
        Assert.NotEqual(Properties(first)["ProductCode"], Properties(second)["ProductCode"]);
    }

    [Fact]
    public void UnversionedFilesCarryAHashSoTheInstallerCanTellChangedFromUnchanged()
    {
        var msi = BuildOk(NewProject(Changed)).OutputPath!;

        var hashed = Query(msi, "SELECT `File_` FROM `MsiFileHash`", 1).Select(r => r[0]).ToHashSet();
        var unversioned = Query(msi, "SELECT `File`, `Version` FROM `File`", 2).Where(r => string.IsNullOrEmpty(r[1])).Select(r => r[0]).ToList();
        Assert.NotEmpty(unversioned);
        Assert.All(unversioned, key => Assert.Contains(key, hashed));
    }

    // ---- unsafe combinations ----

    [Fact]
    public void ReplaceChangedWithAFixedProductCodeIsIgnoredWithAWarning()
    {
        var result = BuildOk(NewProject(p => Changed(p with { Product = p.Product with { ProductCode = Guid.Parse("99999999-2222-3333-4444-555555555555") } })));

        Assert.Contains(result.Diagnostics, d => d.Code == UpgradeBuildCodes.ReplaceFixedProductCode && d.Severity == Severity.Warning);
        Assert.DoesNotContain(Query(result.OutputPath!, "SELECT `Action` FROM `InstallExecuteSequence`", 1), r => r[0] == "RemoveExistingProducts");
        Assert.False(Properties(result.OutputPath!).ContainsKey("INSTALLO_REPLACE_CHANGED"));
    }

    [Fact]
    public void ReplaceChangedWithAllowDowngradeIsAnError()
    {
        var result = Build(NewProject(p => Changed(p) with { Upgrade = new UpgradeSpec(AllowDowngrade: true) { Replace = UpgradeReplace.Changed } }));

        var error = Assert.Single(Errors(result), d => d.Code == UpgradeBuildCodes.ReplaceAllowDowngrade);
        Assert.Contains("allowDowngrade", error.Message);
        Assert.False(result.Success);
    }

    [Fact]
    public void ReplaceAllAndAllowDowngradeStillBuilds()
    {
        BuildOk(NewProject(p => p with { Upgrade = new UpgradeSpec(AllowDowngrade: true) }));
    }

    [NativeCaFact]
    public void ReplaceChangedRejectsAnUninstallScriptThatRunsDuringUpgrade()
    {
        Directory.CreateDirectory(Path.Combine(Project, "app", "scripts"));
        File.WriteAllText(Path.Combine(Project, "app", "scripts", "stop.ps1"), "exit 0");
        InstalloProject With(bool duringUpgrade) => NewProject(p => Changed(p) with
        {
            Scripts = [new ScriptSpec(@"scripts\stop.ps1") { When = [ScriptPhase.Uninstall], DuringUpgrade = duringUpgrade }],
        });

        Assert.Contains(Errors(Build(With(true))), d => d.Code == UpgradeBuildCodes.ReplaceScriptDuringUpgrade);
        BuildOk(With(false)); // skipped during an upgrade anyway, so nothing runs late
    }

    [Fact]
    public void ReplaceChangedRejectsInstrumentationThatUnregistersDuringUpgrade()
    {
        File.WriteAllText(Path.Combine(Project, "app", "Provider.man"), "<instrumentationManifest/>");
        File.WriteAllText(Path.Combine(Project, "app", "Counters.man"), "<instrumentationManifest/>");
        InstalloProject With(bool duringUpgrade) => NewProject(p => Changed(p) with
        {
            Instrumentation = new InstrumentationSpec
            {
                EtwManifests = [new EtwManifestSpec("Provider.man", DuringUpgrade: duringUpgrade)],
                PerfCounters = [new PerfCounterSpec("Counters.man", DuringUpgrade: duringUpgrade)],
            },
        });

        var errors = Errors(Build(With(true))).Where(d => d.Code == UpgradeBuildCodes.ReplaceInstrumentationDuringUpgrade).ToList();
        Assert.Equal(2, errors.Count);
        BuildOk(With(false));
    }

    [Fact]
    public void ReplaceAllAcceptsTheSameInstrumentationAndScriptSettings()
    {
        File.WriteAllText(Path.Combine(Project, "app", "Provider.man"), "<instrumentationManifest/>");
        BuildOk(NewProject(p => p with { Instrumentation = new InstrumentationSpec { EtwManifests = [new EtwManifestSpec("Provider.man", DuringUpgrade: true)] } }));
    }

    // ---- Upgrade Guard ----

    [Fact]
    public void UpgradeGuardAcceptsTheLateRemoveExistingProductsOfReplaceChanged()
    {
        var previous = BuildOk(NewProject(p => WithVersion(p, V1)), "prev.msi").OutputPath!;
        var current = BuildOk(NewProject(p => WithVersion(Changed(p), V2)), "cur.msi").OutputPath!;

        Assert.DoesNotContain(UpgradeGuard.Compare(previous, current), d => d.Code == UpgradeCodes.RemoveExistingTooLate);
    }

    [Fact]
    public void UpgradeGuardStillWarnsAboutALateRemoveExistingProductsWithoutTheMarker()
    {
        var previous = BuildOk(NewProject(p => WithVersion(p, V1)), "prev.msi").OutputPath!;
        var current = BuildOk(NewProject(p => WithVersion(Changed(p), V2)), "cur.msi").OutputPath!;
        var edited = Path.Combine(Root, "out", "edited.msi");
        File.Copy(current, edited, true);
        using (var db = Installo.Core.Msi.MsiDatabase.OpenTransact(edited))
        {
            db.Execute("DELETE FROM `Property` WHERE `Property` = 'INSTALLO_REPLACE_CHANGED'");
            db.Commit();
        }

        Assert.Contains(UpgradeGuard.Compare(previous, edited), d => d.Code == UpgradeCodes.RemoveExistingTooLate);
    }
}
