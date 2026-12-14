using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Tests.Build;
using Installo.Core.Transforms;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Transforms;

public sealed class TransformTests(ITestOutputHelper output) : BuildTestBase
{
    private string BuildBase(Func<InstalloProject, InstalloProject>? change = null) =>
        BuildOk(NewProject(p => change is null ? p : change(p))).OutputPath!;

    private string Mst => Path.Combine(Root, "out", "custom.mst");

    private static KeyValuePair<string, string> Set(string name, string value) => new(name, value);

    [Fact]
    public void Set_properties_changes_exactly_the_expected_rows()
    {
        string msi = BuildBase();
        var diags = TransformBuilder.Create(new TransformRequest(msi, Mst)
        {
            Properties = [Set("ARPNOREMOVE", "1"), Set("INSTALLLEVEL", "3")],
        });
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);

        var changes = TransformInspector.Show(msi, Mst);
        foreach (TransformChange c in changes)
        {
            output.WriteLine($"{c.Table} | {c.Column} | {c.Row} | {c.Current} -> {c.Data}");
        }

        Assert.All(changes, c => Assert.Equal("Property", c.Table));
        Assert.Contains(changes, c => c.Row == "ARPNOREMOVE");
        Assert.Contains(changes, c => c.Row == "INSTALLLEVEL" && c.Data == "3" && c.Current == "1");
        Assert.Equal(2, changes.Select(c => c.Row).Distinct().Count());

        // The original is untouched and the transform really changes a copy.
        Assert.Equal("1", Properties(msi)["INSTALLLEVEL"]);
        string work = Path.Combine(Root, "apply");
        Directory.CreateDirectory(work);
        string transformed = TransformInspector.ApplyToCopy(msi, Mst, work);
        var props = Properties(transformed);
        Assert.Equal("1", props["ARPNOREMOVE"]);
        Assert.Equal("3", props["INSTALLLEVEL"]);
    }

    [Fact]
    public void Transform_summary_carries_product_validation()
    {
        string msi = BuildBase();
        TransformBuilder.Create(new TransformRequest(msi, Mst) { Properties = [Set("ARPNOREMOVE", "1")] });

        // Windows Installer enforces these flags when the transform is applied during an install (not in MsiDatabaseApplyTransform),
        // so the test checks what is stored in the transform summary.
        TransformInspector.TransformInfo exact = TransformInspector.ReadInfo(Mst);
        Assert.True(exact.ChecksProductCode);
        Assert.True(exact.ChecksUpgradeCode);
        Assert.True(exact.ChecksVersion);
        Assert.Contains(Properties(msi)["ProductCode"], exact.Codes);

        string family = Path.Combine(Root, "out", "family.mst");
        TransformBuilder.Create(new TransformRequest(msi, family) { Properties = [Set("ARPNOREMOVE", "1")], Scope = TransformScope.Family });
        TransformInspector.TransformInfo info = TransformInspector.ReadInfo(family);
        Assert.False(info.ChecksProductCode);
        Assert.True(info.ChecksUpgradeCode);

        string none = Path.Combine(Root, "out", "none.mst");
        TransformBuilder.Create(new TransformRequest(msi, none) { Properties = [Set("ARPNOREMOVE", "1")], Scope = TransformScope.None });
        Assert.Equal(0, TransformInspector.ReadInfo(none).ValidationFlags);
    }

    [Fact]
    public void Family_scope_applies_to_other_versions()
    {
        string msi = BuildBase();
        var diags = TransformBuilder.Create(new TransformRequest(msi, Mst) { Properties = [Set("ARPNOREMOVE", "1")], Scope = TransformScope.Family });
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
        string other = BuildOk(NewProject(p => p with { Product = p.Product with { Version = new MsiVersion(9, 0, 0) } }), "other.msi").OutputPath!;
        string copy = TransformInspector.ApplyToCopy(other, Mst, Directory.CreateDirectory(Path.Combine(Root, "x")).FullName);
        Assert.Equal("1", Properties(copy)["ARPNOREMOVE"]);
    }

    [Fact]
    public void Lower_case_property_is_an_error()
    {
        string msi = BuildBase();
        var diags = TransformBuilder.Create(new TransformRequest(msi, Mst) { Properties = [Set("ProductName", "x")] });
        Assert.Contains(diags, d => d.Code == TransformCodes.InvalidPropertyName && d.Severity == Severity.Error);
        Assert.False(File.Exists(Mst));
    }

    [Fact]
    public void Unknown_property_warns_and_is_added()
    {
        string msi = BuildBase();
        var diags = TransformBuilder.Create(new TransformRequest(msi, Mst) { Properties = [Set("SERVERURL", "https://x")] });
        Assert.Contains(diags, d => d.Code == TransformCodes.PropertyUnknown && d.Severity == Severity.Warning);
        Assert.Contains(TransformInspector.Show(msi, Mst), c => c.Table == "Property" && c.Row == "SERVERURL" && c.Data == "https://x");
    }

    [Fact]
    public void Property_used_by_custom_action_must_be_secure()
    {
        string msi = BuildBase();
        string copy = Path.Combine(Root, "out", "ca.msi");
        File.Copy(msi, copy);
        using (MsiDatabase db = MsiDatabase.OpenTransact(copy))
        {
            db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "LICENSEKEY", "none");
            db.Execute("INSERT INTO `CustomAction` (`Action`, `Type`, `Source`, `Target`) VALUES (?, ?, ?, ?)", "SetData", 51, "Deferred", "[LICENSEKEY]");
            db.Commit();
        }

        var diags = TransformBuilder.Create(new TransformRequest(copy, Mst) { Properties = [Set("LICENSEKEY", "ABC")] });
        Assert.Contains(diags, d => d.Code == TransformCodes.PropertyNotSecure && d.Severity == Severity.Warning);
        Assert.True(File.Exists(Mst));
    }

    [Fact]
    public void Disable_feature_sets_level_zero_and_unknown_feature_fails()
    {
        string msi = BuildBase();
        var bad = TransformBuilder.Create(new TransformRequest(msi, Mst) { DisabledFeatures = ["Nope"] });
        Assert.Contains(bad, d => d.Code == TransformCodes.FeatureNotFound);

        var ok = TransformBuilder.Create(new TransformRequest(msi, Mst) { DisabledFeatures = ["Main"] });
        Assert.DoesNotContain(ok, d => d.Severity == Severity.Error);
        var changes = TransformInspector.Show(msi, Mst);
        Assert.Contains(changes, c => c.Table == "Feature" && c.Column == "Level" && c.Data == "0");
        Assert.All(changes, c => Assert.Equal("Feature", c.Table));
    }

    [Fact]
    public void From_diffs_a_hand_edited_copy()
    {
        string msi = BuildBase();
        string edited = Path.Combine(Root, "out", "edited.msi");
        File.Copy(msi, edited);
        using (MsiDatabase db = MsiDatabase.OpenTransact(edited))
        {
            db.Execute("UPDATE `Property` SET `Value` = ? WHERE `Property` = ?", "Edited Name", "ProductName");
            db.Commit();
        }

        var diags = TransformBuilder.Create(new TransformRequest(msi, Mst) { FromMsi = edited, Properties = [Set("ARPNOREMOVE", "1")] });
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
        var rows = TransformInspector.Show(msi, Mst).Select(c => c.Row).Distinct().Order().ToArray();
        Assert.Equal(["ARPNOREMOVE", "ProductName"], rows);
    }

    [Fact]
    public void Identical_copy_reports_no_changes()
    {
        string msi = BuildBase();
        var diags = TransformBuilder.Create(new TransformRequest(msi, Mst) { FromMsi = msi });
        Assert.Contains(diags, d => d.Code == TransformCodes.NoChanges);
    }

    [Fact]
    public void Embedded_ui_rows_and_streams_survive_a_transform()
    {
        // Stands in for an Installo build with the modern embedded UI (the native DLL may not be built on this machine):
        // a MsiEmbeddedUI table whose rows carry binary streams.
        string msi = BuildBase();
        string ui = Path.Combine(Root, "out", "ui.msi");
        File.Copy(msi, ui);
        byte[] payload = [.. Enumerable.Range(0, 2000).Select(i => (byte)(i * 7))];
        string payloadFile = Path.Combine(Root, "ui.bin");
        File.WriteAllBytes(payloadFile, payload);
        using (MsiDatabase db = MsiDatabase.OpenTransact(ui))
        {
            db.Execute("CREATE TABLE `MsiEmbeddedUI` (`MsiEmbeddedUI` CHAR(72) NOT NULL, `FileName` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `MessageFilter` LONG, `Data` OBJECT PRIMARY KEY `MsiEmbeddedUI`)");
            db.Execute("INSERT INTO `MsiEmbeddedUI` (`MsiEmbeddedUI`, `FileName`, `Attributes`, `MessageFilter`, `Data`) VALUES (?, ?, ?, ?, ?)",
                "InstalloUI", "Installo.Ui.dll", 1, null, new FileInfo(payloadFile));
            db.Commit();
        }

        string mst = Path.Combine(Root, "out", "ui.mst");
        var diags = TransformBuilder.Create(new TransformRequest(ui, mst) { Properties = [Set("ARPNOREMOVE", "1")] });
        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
        Assert.All(TransformInspector.Show(ui, mst), c => Assert.Equal("Property", c.Table));

        string work = Directory.CreateDirectory(Path.Combine(Root, "apply")).FullName;
        string transformed = TransformInspector.ApplyToCopy(ui, mst, work);
        Assert.Equal("Installo.Ui.dll", Query(transformed, "SELECT `FileName` FROM `MsiEmbeddedUI`", 1).Single()[0]);
        using MsiDatabase check = MsiDatabase.OpenReadOnly(transformed);
        foreach (MsiRecord r in check.Query("SELECT `Data` FROM `MsiEmbeddedUI`"))
        {
            using (r)
            {
                Assert.Equal(payload, r.ReadStream(1));
            }
        }
    }

    [Fact]
    public void Transformed_package_passes_ice()
    {
        string msi = BuildBase();
        TransformBuilder.Create(new TransformRequest(msi, Mst) { Properties = [Set("ARPNOREMOVE", "1")] });
        var diags = TransformInspector.ValidateWithIce(msi, Mst);
        foreach (Diagnostic d in diags)
        {
            output.WriteLine(d.ToString());
        }

        Assert.DoesNotContain(diags, d => d.Code == TransformCodes.ApplyFailed);
        if (diags.Any(d => d.Code == TransformCodes.ValidationUnavailable))
        {
            output.WriteLine("SKIPPED: darice.cub not found.");
            return;
        }

        Assert.DoesNotContain(diags, d => d.Severity == Severity.Error);
    }
}
