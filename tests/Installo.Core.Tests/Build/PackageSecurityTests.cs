using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Build-time security rules for the native actions and permissions (references, hidden properties, lint).</summary>
public sealed class PackageSecurityTests : BuildTestBase
{
    private string WriteProjectFile(string name, string content)
    {
        var path = Path.Combine(Project, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return name;
    }

    private static Dictionary<string, string> Grant(string account, string right) => new() { [account] = right };

    // ---------------------------------------------------------------- L1: brackets in XPath, pointers and raw JSON survive

    [NativeCaFact]
    public void ConfigEdit_XPathPointerAndRawJsonWithBracketsSurviveUnchanged()
    {
        WriteProjectFile(@"app\app.config", "<configuration><appSettings><add key=\"Port\" value=\"1\"/></appSettings></configuration>");
        var project = NewProject(p => p with
        {
            ConfigEdits =
            [
                new ConfigEditSpec("app.config", ConfigFormat.Xml, "//add[@key='Port']/@value", "[HTTP_PORT]"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/Servers/0/Url", "x"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/Servers", "[{\"a\":[1,2]}]", "raw"),
            ],
        });

        var msi = BuildOk(project).OutputPath!;

        var xml = Query(msi, "SELECT `XPath`, `Value` FROM `InstalloXmlEdit`", 2).Single();
        Assert.Equal("//add[@key='Port']/@value", xml[0]);
        Assert.Equal("[HTTP_PORT]", xml[1]);
        var json = Query(msi, "SELECT `Pointer`, `Value` FROM `InstalloJsonEdit`", 2);
        Assert.Contains(json, r => r[0] == "/Servers/0/Url");
        Assert.Contains(json, r => r[0] == "/Servers" && r[1] == "[{\"a\":[1,2]}]");
    }

    [NativeCaFact]
    public void ConfigEdit_PropertyReferenceInAnXPathOrPointer_IsAnError()
    {
        WriteProjectFile(@"app\app.config", "<configuration/>");
        var project = NewProject(p => p with
        {
            ConfigEdits =
            [
                new ConfigEditSpec("app.config", ConfigFormat.Xml, "//add[@key='[HTTP_PORT]']/@value", "1"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/Kestrel/[HTTP_PORT]", "1"),
            ],
        });

        var errors = Errors(Build(project)).Where(d => d.Code == BuildCodes.NativeReferenceNotExpanded).ToArray();

        Assert.Equal(2, errors.Length);
        Assert.Contains(errors, d => d.Message.Contains("XPath"));
        Assert.Contains(errors, d => d.Message.Contains("Pointer"));
    }

    [NativeCaFact]
    public void FirewallName_WithAPropertyReference_IsAnError()
    {
        var project = NewProject(p => p with { Firewall = [new FirewallSpec("Acme [HTTP_PORT]", Port: "80")] });

        Assert.Contains(Errors(Build(project)), d => d.Code == BuildCodes.NativeReferenceNotExpanded && d.Message.Contains("Name"));
    }

    [Fact]
    public void EnvironmentReferenceInANativeValue_IsAnError()
    {
        var problems = NativeCustomActions.Validate(new NativeCustomActionSpecs { JsonEdits = [new("J", "C", "f", "/a", @"[%TEMP]\x")] });

        var problem = Assert.Single(problems);
        Assert.Contains("environment reference", problem);
    }

    // ---------------------------------------------------------------- M1: hidden properties and action types

    [NativeCaFact]
    public void NativeActionData_IsHiddenInTheLogAndTheTargetIsHidden()
    {
        var project = NewProject(p => p with
        {
            Firewall = [new FirewallSpec("Acme web", Port: "8080")],
            ConfigEdits = [new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/a", "b")],
        });

        var msi = BuildOk(project).OutputPath!;

        var hidden = Properties(msi)["MsiHiddenProperties"].Split(';');
        foreach (var name in new[] { "InstalloFirewallExec", "InstalloFirewallRollback", "InstalloJsonEditExec", "InstalloJsonEditRollback", "InstalloCommit" })
        {
            Assert.Contains(name, hidden);
        }

        Assert.DoesNotContain("InstalloFirewallSchedule", hidden);
        var actions = Query(msi, "SELECT `Action`, `Type` FROM `CustomAction`", 2);
        Assert.Equal("11265", actions.Single(a => a[0] == "InstalloFirewallExec")[1]);
        Assert.Equal("11521", actions.Single(a => a[0] == "InstalloFirewallRollback")[1]);
        Assert.Equal("11777", actions.Single(a => a[0] == "InstalloCommit")[1]);
        Assert.Equal("1", actions.Single(a => a[0] == "InstalloFirewallSchedule")[1]);
    }

    [Fact]
    public void WithoutNativeActions_NothingIsHidden()
    {
        var msi = BuildOk(NewProject()).OutputPath!;

        Assert.DoesNotContain("MsiHiddenProperties", Properties(msi).Keys);
    }

    // ---------------------------------------------------------------- H2 (d): raw SDDL

    [Fact]
    public void RawSddl_WithAPropertyReference_IsAnError()
    {
        var project = NewProject(p => p with
        {
            Permissions = [new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string>(), "D:(A;OICI;FA;;;SY)(A;OICI;FA;;;[ACCOUNT])")],
        });

        var error = Assert.Single(Errors(Build(project)));

        Assert.Equal(BuildCodes.InvalidPermission, error.Code);
        Assert.Contains("property references are not supported", error.Message);
    }

    [Fact]
    public void GrantAccount_WithAPropertyReference_IsAnError()
    {
        var project = NewProject(p => p with
        {
            Permissions = [new PermissionSpec(PermissionTarget.Path, "data",
                new Dictionary<string, IReadOnlyList<string>> { ["[APP_ADMINS]"] = ["full"] })],
        });

        var error = Assert.Single(Errors(Build(project)));

        Assert.Equal(BuildCodes.InvalidPermission, error.Code);
        Assert.Contains("property references are not supported", error.Message);
    }

    // ---------------------------------------------------------------- L11: lint

    [Fact]
    public void RawSddl_GrantingUsersWrite_WarnsAndAdministratorOnlyDoesNot()
    {
        var risky = NewProject(p => p with
        {
            Permissions = [new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string>(), "D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;BU)")],
        });
        var safe = NewProject(p => p with
        {
            Permissions = [new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string>(), "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FRFX;;;BU)")],
        });

        Assert.Contains(BuildOk(risky).Diagnostics, d => d.Code == BuildCodes.PermissionRawSddlNonAdmin && d.Severity == Severity.Warning);
        Assert.DoesNotContain(BuildOk(safe, "safe.msi").Diagnostics, d => d.Code == BuildCodes.PermissionRawSddlNonAdmin);
    }

    [Theory]
    [InlineData("Interactive")]
    [InlineData(@"CONTOSO\ops")]
    [InlineData("Authenticated Users")]
    [InlineData("Everyone")]
    public void Permissions_MoreNonAdminTrustees_AreLintedLikeUsers(string account)
    {
        var project = NewProject(p => p with
        {
            Permissions = [new PermissionSpec(PermissionTarget.Path, "", Grant(account, "modify"))],
        });

        var diagnostics = BuildOk(project).Diagnostics;

        Assert.Contains(diagnostics, d => d.Code == BuildCodes.PermissionWritableProgramFiles);
    }

    [Fact]
    public void Permissions_ServiceAndAdministratorTrustees_AreNotLinted()
    {
        var project = NewProject(p => p with
        {
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Path, "", new Dictionary<string, string> { [@"NT SERVICE\Svc"] = "full", ["LocalService"] = "modify", ["Administrators"] = "full" }),
            ],
        });

        var diagnostics = BuildOk(project).Diagnostics;

        Assert.DoesNotContain(diagnostics, d => d.Code is BuildCodes.PermissionWritableProgramFiles or BuildCodes.PermissionChangeSecurity or BuildCodes.NativeTargetUserWritable);
    }

    [NativeCaFact]
    public void ConfigEdit_InProgramData_WarnsThatTheElevatedEditWillBeRefused()
    {
        var project = NewProject(p => p with
        {
            InstallDir = @"[CommonAppDataFolder]\Test Co\Test App",
            ConfigEdits = [new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/a", "b")],
        });

        var warning = Assert.Single(BuildOk(project).Diagnostics, d => d.Code == BuildCodes.NativeTargetUserWritable);

        Assert.Equal(Severity.Warning, warning.Severity);
        Assert.Contains("refuses", warning.Message);
    }

    [NativeCaFact]
    public void ConfigEdit_UnderProgramFiles_DoesNotWarn()
    {
        var project = NewProject(p => p with { ConfigEdits = [new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/a", "b")] });

        Assert.DoesNotContain(BuildOk(project).Diagnostics, d => d.Code == BuildCodes.NativeTargetUserWritable);
    }

    [NativeCaFact]
    public void ConfigEdit_InAFolderTheProjectLetsUsersWrite_Warns()
    {
        var project = NewProject(p => p with
        {
            ConfigEdits = [new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/a", "b")],
            Permissions = [new PermissionSpec(PermissionTarget.Path, "data", Grant("Users", "modify"))],
        });

        Assert.Contains(BuildOk(project).Diagnostics, d => d.Code == BuildCodes.NativeTargetUserWritable && d.Message.Contains("permission entry"));
    }

    [NativeCaFact]
    public void FirewallProgram_InAFolderUsersCanWrite_Warns()
    {
        var project = NewProject(p => p with
        {
            Firewall = [new FirewallSpec("Acme tool", Program: "Tool.exe")],
            Permissions = [new PermissionSpec(PermissionTarget.Path, "", Grant("Users", "modify"))],
        });

        var diagnostics = BuildOk(project).Diagnostics;

        Assert.Contains(diagnostics, d => d.Code == BuildCodes.NativeTargetUserWritable && d.Message.Contains("firewall rule 'Acme tool'"));
    }

    [NativeCaFact]
    public void ScheduledTask_RunningFromATempFolder_Warns()
    {
        WriteProjectFile(@"tasks\bad.xml", "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions><Exec><Command>%TEMP%\\run.exe</Command></Exec></Actions></Task>");
        WriteProjectFile(@"tasks\good.xml", "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions><Exec><Command>C:\\Program Files\\Acme\\run.exe</Command></Exec></Actions></Task>");
        var project = NewProject(p => p with
        {
            ScheduledTasks = [new ScheduledTaskModel(@"\Acme\Bad", @"tasks\bad.xml"), new ScheduledTaskModel(@"\Acme\Good", @"tasks\good.xml")],
        });

        var warnings = BuildOk(project).Diagnostics.Where(d => d.Code == BuildCodes.NativeTargetUserWritable).ToArray();

        var warning = Assert.Single(warnings);
        Assert.Contains(@"\Acme\Bad", warning.Message);
    }
}
