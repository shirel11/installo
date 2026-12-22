using Installo.Core.Analysis;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Tests.Build;

namespace Installo.Core.Tests.Analysis;

/// <summary>Reads MSIs built by the Installo builder and checks the plain-language report.</summary>
public sealed class MsiExplainerTests : BuildTestBase
{
    public MsiExplainerTests()
    {
        var app = Path.Combine(Project, "app");
        Directory.CreateDirectory(Path.Combine(app, "scripts"));
        File.WriteAllText(Path.Combine(app, "scripts", "setup.ps1"), "exit 0");
    }

    [Fact]
    public void PerMachine_product_basics()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        var e = MsiExplainer.Explain(msi);

        Assert.Equal("Test App", e.ProductName);
        Assert.Equal("Test Co", e.Manufacturer);
        Assert.Equal("1.2.3", e.Version);
        Assert.Equal("x64", e.Platform);
        Assert.Equal("Installo", e.CreatedBy);
        Assert.Equal(ExplainScope.PerMachine, e.Scope);
        Assert.StartsWith("[ProgramFiles64Folder]", e.InstallFolder, StringComparison.Ordinal);
        Assert.EndsWith(@"\Test Co\Test App", e.InstallFolder, StringComparison.Ordinal);
        Assert.Equal(Properties(msi)["ProductCode"], e.ProductCode);
        Assert.True(e.FileCount >= 4);
        Assert.True(e.TotalSizeBytes > 0);
        Assert.Contains(e.Features, f => f.Id == "Main");
        Assert.False(e.Signature.Signed);
        Assert.Contains(e.Diagnostics, d => d.Code == "INS8202");
        Assert.Equal($"msiexec /x {e.ProductCode} /qn /norestart /l*v \"uninstall.log\"", e.SilentUninstall);
        Assert.StartsWith("msiexec /i \"out.msi\" /qn /norestart", e.SilentInstall, StringComparison.Ordinal);
        Assert.True(e.Registry.Total >= 0);
    }

    [Fact]
    public void Dual_scope_is_single_package_authoring()
    {
        var e = MsiExplainer.Explain(BuildOk(NewProject(p => p with { Scope = InstallScope.Dual })).OutputPath!);
        Assert.Equal(ExplainScope.Either, e.Scope);
        Assert.Contains("per-user by default", e.ScopeNote, StringComparison.Ordinal);
    }

    [Fact]
    public void PerUser_scope_is_per_user_even_when_elevated()
    {
        var e = MsiExplainer.Explain(BuildOk(NewProject(p => p with { Scope = InstallScope.PerUser })).OutputPath!);
        Assert.Equal(ExplainScope.PerUser, e.Scope);
        Assert.Contains("even when started elevated", e.ScopeNote, StringComparison.Ordinal);
    }

    [Fact]
    public void Service_is_installed_and_controlled()
    {
        var project = NewProject(p => p with
        {
            Services = [new ServiceSpec("TestSvc", "Test Service", null, "Tool.exe", null, "NetworkService", null, ServiceStart.Auto, ["Tcpip"])],
        });
        var e = MsiExplainer.Explain(BuildOk(project).OutputPath!);

        var service = Assert.Single(e.ServicesInstalled);
        Assert.Equal("TestSvc", service.Name);
        Assert.Equal("Automatic", service.StartType);
        Assert.Contains("NetworkService", service.Account, StringComparison.Ordinal);
        Assert.Contains("Tcpip", service.Dependencies);
        var control = Assert.Single(e.ServicesControlled);
        Assert.True(control.InstalledByPackage);
        Assert.Contains("start on install", control.Actions);
        Assert.Contains("delete on uninstall", control.Actions);
    }

    [NativeCaFact]
    public void Deferred_no_impersonate_script_is_high_risk_and_runs_as_system()
    {
        var project = NewProject(p => p with { Scripts = [new ScriptSpec(@"scripts\setup.ps1")] });
        var e = MsiExplainer.Explain(BuildOk(project).OutputPath!);

        var action = Assert.Single(e.CustomActions, a => a.Name == "InstalloScript1Install");
        Assert.Equal(ActionRisk.High, action.Risk);
        Assert.Equal("Dll", action.Kind);
        Assert.Equal("Deferred", action.Timing);
        Assert.True(action.NoImpersonate);
        Assert.Equal("SYSTEM", action.RunsAs);
        Assert.True(action.Scheduled);
        Assert.Equal("NOT Installed", action.Condition);
        Assert.Equal(ActionRisk.High, e.CustomActions[0].Risk);
        Assert.Contains(e.Diagnostics, d => d.Code == "INS8201");
    }

    [Fact]
    public void Major_upgrade_rows_are_described()
    {
        var e = MsiExplainer.Explain(BuildOk(NewProject()).OutputPath!);

        Assert.NotEmpty(e.Upgrades);
        Assert.All(e.Upgrades, u => Assert.True(u.OwnFamily));
        Assert.Contains(e.Upgrades, u => u.Effect == "Removes" && u.Summary.Contains("older than", StringComparison.Ordinal));
        Assert.Contains(e.Upgrades, u => u.Effect == "Detects only");
    }

    [Fact]
    public void Public_properties_are_upper_case_and_secrets_are_hidden()
    {
        var project = NewProject(p => p with
        {
            Properties = new Dictionary<string, string> { ["SERVERURL"] = "https://x.test", ["DB_PASSWORD"] = "hunter2" },
        });
        var e = MsiExplainer.Explain(BuildOk(project).OutputPath!);

        Assert.Equal("https://x.test", e.PublicProperties.Single(p => p.Name == "SERVERURL").Default);
        Assert.Equal("********", e.PublicProperties.Single(p => p.Name == "DB_PASSWORD").Default);
        Assert.DoesNotContain(e.PublicProperties, p => p.Name == "ProductName");
        Assert.All(e.PublicProperties, p => Assert.Equal(p.Name.ToUpperInvariant(), p.Name));
    }

    [Fact]
    public void Missing_file_and_non_msi_throw()
    {
        Assert.Throws<FileNotFoundException>(() => MsiExplainer.Explain(Path.Combine(Root, "nope.msi")));
        var bad = Path.Combine(Root, "bad.msi");
        File.WriteAllText(bad, "not an msi");
        Assert.Throws<MsiException>(() => MsiExplainer.Explain(bad));
    }
}
