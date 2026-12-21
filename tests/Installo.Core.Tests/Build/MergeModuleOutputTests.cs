using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Build;

/// <summary>Building a merge module (YAML <c>module:</c>) and merging it back into a package with the reader (nothing is installed).</summary>
public sealed class MergeModuleOutputTests(ITestOutputHelper output) : BuildTestBase
{
    private static readonly Guid ModuleGuid = Guid.Parse("6F1E3D2A-1B2C-4D5E-8F90-A1B2C3D4E5F6");
    private const string Suffix = "6F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6";

    private InstalloProject NewModule(Func<InstalloProject, InstalloProject>? change = null) =>
        NewProject(p =>
        {
            var module = new ModuleSpec("AcmeRuntime", ModuleGuid, "2.1.0", "Acme")
            {
                Dependencies = [new ModuleReference("Other." + Suffix.Replace("6F1E", "7F1E"), 0, "1.0")],
            };
            p = p with
            {
                Module = module,
                Product = new ProductInfo(module.Id, module.Manufacturer, new Installo.Core.Ids.MsiVersion(2, 1, 0), module.Guid),
                Features = [],
                Ui = new UiSpec(UiStyle.None),
                Registry = [new RegistrySpec(RegistryRoot.Hklm, @"Software\Acme\Runtime", "Path", "[INSTALLDIR]", RegistryValueType.String)],
                Shortcuts = [new ShortcutSpec("Acme Tool", "Tool.exe", ShortcutLocation.StartMenu)],
            };
            return change is null ? p : change(p);
        });

    private string BuildModule(InstalloProject? project = null)
    {
        var result = Build(project ?? NewModule(), "AcmeRuntime.msm");
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        return result.OutputPath!;
    }

    [Fact]
    public void Module_has_module_tables_and_no_product_tables()
    {
        var msm = BuildModule();
        Assert.False(MsiHasTable(msm, "CustomAction"), "product custom actions (ARP, upgrade) must not be in a module");
        Assert.False(MsiHasTable(msm, "LaunchCondition"), "the downgrade launch condition must not be in a module");
        foreach (var table in new[] { "Property", "Feature", "Media", "Upgrade" })
        {
            Assert.False(MsiHasTable(msm, table), table + " must not be in a merge module");
        }

        // mergemod.cub wants these present and empty.
        Assert.Empty(Query(msm, "SELECT `Action` FROM `InstallExecuteSequence`", 1));
        Assert.Empty(Query(msm, "SELECT `Feature_` FROM `FeatureComponents`", 1));

        var signature = Query(msm, "SELECT `ModuleID`, `Language`, `Version` FROM `ModuleSignature`", 3).Single();
        Assert.Equal("AcmeRuntime." + Suffix + "|0|2.1.0", string.Join("|", signature));
        Assert.Single(Query(msm, "SELECT `RequiredID` FROM `ModuleDependency`", 1));

        // Every key the module defines ends in the module GUID, and ModuleComponents lists every component.
        var components = Query(msm, "SELECT `Component`, `Directory_` FROM `Component`", 2);
        Assert.NotEmpty(components);
        Assert.All(components, c => Assert.EndsWith("." + Suffix, c[0]));
        Assert.Equal(components.Count, Query(msm, "SELECT `Component` FROM `ModuleComponents`", 1).Count);
        Assert.All(Query(msm, "SELECT `File`, `Component_` FROM `File`", 2), f => Assert.EndsWith("." + Suffix, f[0]));

        // The install folder is the redirect folder; the registry value points at it.
        Assert.Contains(Query(msm, "SELECT `Directory`, `Directory_Parent`, `DefaultDir` FROM `Directory`", 3),
            d => d[0] == MergeModuleWriter.RedirectFolder && d[1] == "TARGETDIR" && d[2] == ".");
        Assert.Contains(Query(msm, "SELECT `Value` FROM `Registry`", 1), r => r[0] == "[MergeRedirectFolder]");

        // Sequences are module sequences; product actions are left out.
        var actions = Query(msm, "SELECT `Action`, `Sequence`, `BaseAction` FROM `ModuleInstallExecuteSequence`", 3);
        Assert.Contains(actions, a => a[0] == "InstallFiles");
        Assert.DoesNotContain(actions, a => a[0] is "FindRelatedProducts" or "RemoveExistingProducts");

        using var db = MsiDatabase.OpenReadOnly(msm);
        Assert.Equal("Merge Module", db.SummaryInfo.Title);
        Assert.Equal("{" + ModuleGuid.ToString("D").ToUpperInvariant() + "}", db.SummaryInfo.RevisionNumber);
        Assert.Equal("x64;0", db.SummaryInfo.Template);
    }

    [Fact]
    public void Module_build_is_deterministic()
    {
        var first = File.ReadAllBytes(BuildModule());
        var second = File.ReadAllBytes(BuildModule());
        Assert.Equal(first, second);
    }

    [Fact]
    public void Built_module_merges_into_a_package_and_passes_ice()
    {
        var msm = BuildModule();
        File.Copy(msm, Path.Combine(Project, "AcmeRuntime.msm"));
        var package = NewProject(p => p with { MergeModules = [new MergeModuleSpec("AcmeRuntime.msm", Directory: @"shared\acme")] });

        // The module needs 'Other', which is not merged: that is reported.
        var refused = Build(package, "refused.msi");
        Assert.Contains(Errors(refused), d => d.Code == MergeModuleCodes.MissingDependency);

        var result = Build(NewProject(p => p with { MergeModules = [new MergeModuleSpec(WithoutDependency(), Directory: @"shared\acme")] }), "merged.msi");
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var msi = result.OutputPath!;

        var registry = Query(msi, "SELECT `Registry`, `Value` FROM `Registry`", 2);
        Assert.Contains(registry, r => r[0]!.EndsWith("." + Suffix, StringComparison.Ordinal) && r[1]!.StartsWith('[') && !r[1]!.Contains("MergeRedirectFolder"));
        var files = Query(msi, "SELECT `File`, `FileName` FROM `File`", 2);
        Assert.Contains(files, f => f[0]!.EndsWith("." + Suffix, StringComparison.Ordinal));
        Assert.Contains(Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1), a => a[0] == "CreateShortcuts");

        string cub;
        try
        {
            cub = IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            output.WriteLine("SKIPPED ICE: darice.cub not found.");
            return;
        }

        var ice = IceValidator.Validate(msi, cub);
        foreach (var d in ice)
        {
            output.WriteLine("ICE " + d);
        }

        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }

    private string WithoutDependency()
    {
        var path = BuildModule(NewModule(p => p with { Module = p.Module! with { Dependencies = [] } }));
        var copy = Path.Combine(Project, "Plain.msm");
        File.Copy(path, copy, true);
        return "Plain.msm";
    }

    [Fact]
    public void Product_only_tables_are_refused()
    {
        var result = Build(NewModule(p => p with { Firewall = [new FirewallSpec("Acme", Port: "8080")] }), "bad.msm");
        Assert.Contains(Errors(result), d => d.Code == MergeModuleCodes.NotSupportedInModule);
    }
}
