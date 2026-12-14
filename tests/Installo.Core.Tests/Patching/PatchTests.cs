using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Patching;
using Installo.Core.Tests.Build;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Patching;

/// <summary>A fact that is skipped, with a clear reason, when PatchWiz.dll (Windows SDK) is not installed.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PatchWizFactAttribute : FactAttribute
{
    public PatchWizFactAttribute()
    {
        if (PatchWizLocator.TryLocate() is null)
        {
            Skip = "PatchWiz.dll was not found. " + PatchWizLocator.MissingMessage;
        }
    }
}

public sealed class PatchTests(ITestOutputHelper output) : BuildTestBase
{
    private static InstalloProject Version(InstalloProject p, MsiVersion v) => p with { Product = p.Product with { Version = v } };

    private string AppDir => Path.Combine(Project, "app");

    /// <summary>Builds v1.0.0, then changes readme.txt and adds <paramref name="newFile"/> and builds v1.0.1.</summary>
    private (string V1, string V2) BuildPair(string newFile = "zz-new.txt")
    {
        string v1 = BuildOk(NewProject(p => Version(p, new MsiVersion(1, 0, 0))), "v1.msi").OutputPath!;
        File.WriteAllText(Path.Combine(AppDir, "readme.txt"), "hello, this is the updated text " + new string('x', 500));
        File.WriteAllText(Path.Combine(AppDir, newFile), "a brand new file");
        string v2 = BuildOk(NewProject(p => Version(p, new MsiVersion(1, 0, 1))), "v2.msi").OutputPath!;
        return (v1, v2);
    }

    private static string[] Codes(IEnumerable<Diagnostic> d) => d.Select(x => x.Code).ToArray();

    [Fact]
    public void Installo_builds_use_a_new_ProductCode_per_version_so_patching_needs_alignment()
    {
        var (v1, v2) = BuildPair();
        Assert.NotEqual(Properties(v1)["ProductCode"], Properties(v2)["ProductCode"]);
        Assert.Equal(Properties(v1)["UpgradeCode"], Properties(v2)["UpgradeCode"]);

        var strict = PatchGuard.Check(v1, v2);
        Assert.Contains(PatchCodes.ProductCodeDiffers, Codes(strict));
        Assert.DoesNotContain(strict, d => d.Code != PatchCodes.ProductCodeDiffers && d.Severity == Severity.Error);

        Assert.DoesNotContain(PatchGuard.Check(v1, v2, allowProductCodeChange: true), d => d.Severity == Severity.Error);
    }

    [Fact]
    public void New_file_sorted_before_existing_ones_shifts_sequences()
    {
        // Finding: Installo numbers files in path order, so a new file that sorts early renumbers the files after it.
        var (v1, v2) = BuildPair("aaa-new.txt");
        var diags = PatchGuard.Check(v1, v2, allowProductCodeChange: true);
        foreach (Diagnostic d in diags)
        {
            output.WriteLine(d.ToString());
        }

        Assert.Contains(PatchCodes.ExistingFileSequence, Codes(diags));
        Assert.Contains(PatchCodes.NewFileSequence, Codes(diags));
    }

    [Fact]
    public void Version_not_increased_and_other_product_are_errors()
    {
        string v1 = BuildOk(NewProject(p => Version(p, new MsiVersion(1, 0, 0))), "a.msi").OutputPath!;
        var same = PatchGuard.Check(v1, v1, allowProductCodeChange: true);
        Assert.Contains(PatchCodes.VersionNotIncreased, Codes(same));

        string other = BuildOk(NewProject(p => Version(p with { Product = p.Product with { UpgradeCode = Guid.NewGuid() } }, new MsiVersion(1, 0, 1))), "b.msi").OutputPath!;
        Assert.Contains(PatchCodes.UpgradeCodeDiffers, Codes(PatchGuard.Check(v1, other, allowProductCodeChange: true)));
    }

    private string Edited(string msi, string name, Action<MsiDatabase> edit)
    {
        string copy = Path.Combine(Root, "out", name);
        File.Copy(msi, copy, true);
        using MsiDatabase db = MsiDatabase.OpenTransact(copy);
        edit(db);
        db.Commit();
        return copy;
    }

    [Fact]
    public void Removed_component_changed_keypath_and_moved_file_are_errors()
    {
        var (v1, v2) = BuildPair();
        var comps = Query(v1, "SELECT `Component`, `KeyPath` FROM `Component`", 2);
        Assert.True(comps.Count >= 2, "needs at least two components");
        var files = Query(v2, "SELECT `File`, `Component_` FROM `File`", 2);

        string removed = Edited(v2, "removed.msi", db => db.Execute("DELETE FROM `Component` WHERE `Component` = ?", comps[^1][0]));
        Assert.Contains(PatchCodes.ComponentRemoved, Codes(PatchGuard.Check(v1, removed, allowProductCodeChange: true)));

        string keyPath = Edited(v2, "keypath.msi", db => db.Execute("UPDATE `Component` SET `KeyPath` = ? WHERE `Component` = ?", comps[1][1], comps[0][0]));
        Assert.Contains(PatchCodes.KeyPathChanged, Codes(PatchGuard.Check(v1, keyPath, allowProductCodeChange: true)));

        string moved = Edited(v2, "moved.msi", db => db.Execute("UPDATE `File` SET `Component_` = ? WHERE `File` = ?", comps[1][0], files.First(f => f[1] == comps[0][0])[0]));
        Assert.Contains(PatchCodes.FileMoved, Codes(PatchGuard.Check(v1, moved, allowProductCodeChange: true)));
    }
    [Fact]
    public void Missing_patchwiz_gives_a_clear_diagnostic()
    {
        var (v1, v2) = BuildPair();
        PatchResult result = PatchBuilder.Create(new PatchRequest(v1, v2, Path.Combine(Root, "out", "x.msp"))
        {
            AlignProductCode = true,
            PatchWizPath = Path.Combine(Root, "no", "PatchWiz.dll"),
        });
        Assert.False(result.Success);
        Diagnostic d = Assert.Single(result.Diagnostics, x => x.Code == PatchCodes.PatchWizMissing);
        Assert.Contains("MSI Tools", d.Message);
    }

    [PatchWizFact]
    public void Patch_is_created_validated_and_described()
    {
        var (v1, v2) = BuildPair();
        string msp = Path.Combine(Root, "out", "update.msp");
        PatchResult result = PatchBuilder.Create(new PatchRequest(v1, v2, msp) { AlignProductCode = true, DisplayName = "Test App 1.0.1 update" });
        foreach (Diagnostic d in result.Diagnostics)
        {
            output.WriteLine(d.ToString());
        }

        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        Assert.True(new FileInfo(msp).Length > 0);

        PatchInfo info = PatchInspector.Read(msp);
        output.WriteLine($"Title={info.Title} Author={info.Manufacturer} Patch={info.PatchCode} Targets={string.Join(",", info.TargetProducts)} Class={info.Classification}");
        foreach (var kv in info.Metadata)
        {
            output.WriteLine($"  {kv.Key} = {kv.Value}");
        }

        foreach (PatchSequenceRow row in info.Sequence)
        {
            output.WriteLine($"  seq {row.Family} {row.ProductCode} {row.Sequence} {row.Attributes}");
        }

        Assert.Equal(Properties(v1)["ProductCode"], info.TargetProducts.Single(), ignoreCase: true);
        Assert.Equal("Update", info.Classification);

        var validation = PatchValidator.Validate(v1, msp, v2);
        foreach (Diagnostic d in validation)
        {
            output.WriteLine(d.ToString());
        }

        Assert.DoesNotContain(validation, d => d.Severity == Severity.Error);
    }
}
