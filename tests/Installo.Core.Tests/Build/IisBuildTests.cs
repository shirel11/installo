using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>The IIS section in the built package: table rows, scaffold, launch condition, hidden password property, errors and lint hints.</summary>
public sealed class IisBuildTests : BuildTestBase
{
    private static IisSpec Sample(Func<IisSpec, IisSpec>? change = null)
    {
        var spec = new IisSpec
        {
            AppPools =
            [
                new IisAppPoolSpec("AcmePool") { IdleTimeoutMinutes = 0, RecycleMinutes = 1740, RecycleAt = ["03:00"] },
                new IisAppPoolSpec("SvcPool") { Identity = @"ACME\svc", PasswordProperty = "POOL_PASSWORD", Existing = "reuse" },
            ],
            Sites =
            [
                new IisSiteSpec("Acme", "data")
                {
                    AppPool = "AcmePool",
                    Bindings = [new IisBindingSpec("http") { Port = "8080", Host = "acme.local" }, new IisBindingSpec("https") { Port = "[HTTPS_PORT]", Certificate = "[CERT_THUMBPRINT]", RequireSni = true, Host = "acme.local" }],
                },
            ],
            Applications = [new IisApplicationSpec("Default Web Site", "/acme", @"data\deep") { AppPool = "AcmePool" }, new IisApplicationSpec("Default Web Site", "/files", ".") { Type = "virtualDirectory" }],
        };
        return change is null ? spec : change(spec);
    }

    private static readonly string[] IisColumns = ["Kind", "Name", "Path", "PhysicalPath", "AppPool", "Bindings", "Runtime", "Pipeline", "Identity", "Account", "PasswordProperty", "StartMode", "IdleMinutes", "RecycleMinutes", "RecycleAt", "Existing"];

    [NativeCaFact]
    public void Rows_launch_condition_and_hidden_password_property()
    {
        var result = BuildOk(NewProject(p => p with { Iis = Sample() }));
        var msi = result.OutputPath!;
        var rows = Query(msi, $"SELECT {string.Join(", ", IisColumns.Select(c => $"`{c}`"))} FROM `InstalloIis`", IisColumns.Length)
            .ToDictionary(r => r[0] + "|" + r[1] + "|" + r[2]);
        Assert.Equal(5, rows.Count);

        var pool = rows["Pool|AcmePool|"];
        Assert.Equal("none|integrated|ApplicationPoolIdentity|~|~|OnDemand|0|1740|03:00|Fail", string.Join("|", pool[6..].Select(c => c ?? "~")));
        var svc = rows["Pool|SvcPool|"];
        Assert.Equal(("SpecificUser", @"ACME\svc", "POOL_PASSWORD", "Reuse"), (svc[8], svc[9], svc[10], svc[15]));

        var site = rows["Site|Acme|"];
        Assert.Equal("[INSTALLDIR]data", site[3]);
        Assert.Equal("AcmePool", site[4]);
        Assert.Equal("http|*|8080|acme.local|||0;https|*|[HTTPS_PORT]|acme.local|[CERT_THUMBPRINT]|My|1", site[5]);
        Assert.Equal(@"[INSTALLDIR]data\deep", rows["App|Default Web Site|/acme"][3]);
        Assert.Equal("[INSTALLDIR]", rows["VDir|Default Web Site|/files"][3]);

        // The password is never written to the package: only the property name is.
        var all = string.Join("\n", Query(msi, "SELECT `Property`, `Value` FROM `Property`", 2).Select(r => r[0] + "=" + r[1]));
        Assert.DoesNotContain("hunter2", all);
        var properties = Properties(msi);
        Assert.Contains("POOL_PASSWORD", properties["MsiHiddenProperties"].Split(';'));
        foreach (var action in new[] { "InstalloIisExec", "InstalloIisRollback" })
        {
            Assert.Contains(action, properties["MsiHiddenProperties"].Split(';'));
        }

        var secure = properties["SecureCustomProperties"].Split(';');
        Assert.Contains("POOL_PASSWORD", secure);
        Assert.Contains("CERT_THUMBPRINT", secure);
        Assert.Contains("HTTPS_PORT", secure);
        Assert.Contains(PackagePlanner_IisMajor, secure);

        // Scaffold: scheduler, rollback and exec actions, hidden targets, sequence 5780 to 5782.
        var actions = Query(msi, "SELECT `Action`, `Type`, `Target` FROM `CustomAction`", 3);
        Assert.Contains(actions, a => a[0] == "InstalloIisSchedule" && a[1] == "1" && a[2] == "Installo_IisSchedule");
        Assert.Contains(actions, a => a[0] == "InstalloIisExec" && a[1] == "11265");
        Assert.Contains(actions, a => a[0] == "InstalloIisRollback" && a[1] == "11521");
        var sequence = Query(msi, "SELECT `Action`, `Condition`, `Sequence` FROM `InstallExecuteSequence`", 3);
        Assert.Contains(sequence, s => s[0] == "InstalloIisSchedule" && s[2] == "5780");
        Assert.Contains(sequence, s => s[0] == "InstalloIisRollback" && s[2] == "5781");
        Assert.Contains(sequence, s => s[0] == "InstalloIisExec" && s[2] == "5782");

        // Launch condition: AppSearch (before LaunchConditions) finds the IIS version in the 64-bit registry view.
        Assert.Contains(sequence, s => s[0] == "AppSearch" && s[2] == "50");
        Assert.Contains(Query(msi, "SELECT `Action`, `Sequence` FROM `InstallUISequence`", 2), s => s[0] == "AppSearch" && s[1] == "50");
        Assert.Empty(Query(msi, "SELECT `Signature` FROM `Signature`", 1)); // the table must exist: AppSearch reads it (error 2228 without it)
        var locator = Assert.Single(Query(msi, "SELECT `Root`, `Key`, `Name`, `Type` FROM `RegLocator`", 4));
        Assert.Equal(@"2|SOFTWARE\Microsoft\InetStp|MajorVersion|18", string.Join("|", locator));
        var condition = Assert.Single(Query(msi, "SELECT `Condition`, `Description` FROM `LaunchCondition`", 2), c => c[0]!.Contains("INSTALLO_IIS_MAJOR", StringComparison.Ordinal));
        Assert.Equal("Installed OR INSTALLO_IIS_MAJOR >= \"#7\"", condition[0]);
        Assert.Contains("Internet Information Services", condition[1]);
        Assert.Contains(result.Diagnostics, d => d.Code == IisBuildCodes.IisLaunchCondition && d.Severity == Severity.Info);
        Assert.Contains(result.Diagnostics, d => d.Code == IisBuildCodes.IisFeaturesHint && d.Message.Contains("IIS-WebServerRole", StringComparison.Ordinal));
    }

    private const string PackagePlanner_IisMajor = "INSTALLO_IIS_MAJOR";

    [NativeCaFact]
    public void A_per_user_package_is_an_error()
    {
        var result = Build(NewProject(p => p with { Scope = InstallScope.PerUser, Iis = Sample() }));
        Assert.Contains(Errors(result), d => d.Code == IisBuildCodes.InvalidIis && d.Message.Contains("per-machine", StringComparison.Ordinal));
    }

    [NativeCaFact]
    public void A_folder_that_is_not_packaged_is_an_error()
    {
        var iis = new IisSpec { Sites = [new IisSiteSpec("S", "missing") { Bindings = [new IisBindingSpec("http")] }] };
        Assert.Contains(Errors(Build(NewProject(p => p with { Iis = iis }))), d => d.Code == IisBuildCodes.IisFolderNotPackaged);
    }

    [NativeCaFact]
    public void An_account_without_a_password_property_is_an_error()
    {
        var iis = new IisSpec { AppPools = [new IisAppPoolSpec("P") { Identity = @"ACME\svc" }] };
        Assert.Contains(Errors(Build(NewProject(p => p with { Iis = iis }))), d => d.Code == IisBuildCodes.InvalidIis);
    }

    [NativeCaFact]
    public void A_32_bit_package_gets_a_warning()
    {
        var iis = new IisSpec { AppPools = [new IisAppPoolSpec("P")] };
        var project = NewProject(p => p with { Platform = Platform.X86, Iis = iis });
        if (NativeCustomActions.FindDll("x86") is null)
        {
            return; // the x86 DLL is not built here
        }

        Assert.Contains(BuildOk(project).Diagnostics, d => d.Code == IisBuildCodes.IisPlatformX86 && d.Severity == Severity.Warning);
    }

    [NativeCaFact]
    public void An_aspnetcore_site_gets_the_hosting_bundle_hint_and_a_runtime_warning()
    {
        File.WriteAllText(Path.Combine(Project, "app", "data", "web.config"), "<configuration><system.webServer><handlers><add name=\"aspNetCore\" modules=\"AspNetCoreModuleV2\"/></handlers></system.webServer></configuration>");
        var iis = new IisSpec
        {
            AppPools = [new IisAppPoolSpec("Core") { ManagedRuntime = "v4.0" }],
            Sites = [new IisSiteSpec("Acme", "data") { AppPool = "Core", Bindings = [new IisBindingSpec("http")] }],
        };
        var result = BuildOk(NewProject(p => p with { Iis = iis }));
        var hint = Assert.Single(result.Diagnostics, d => d.Code == IisBuildCodes.IisNeedsHostingBundle);
        Assert.Equal(Severity.Info, hint.Severity);
        Assert.Contains("Hosting Bundle", hint.Message);
        Assert.Contains(result.Diagnostics, d => d.Code == IisBuildCodes.IisPoolRuntimeForAspNetCore && d.Severity == Severity.Warning);
    }

    [NativeCaFact]
    public void A_static_site_gets_no_hosting_bundle_hint()
    {
        var iis = new IisSpec { Sites = [new IisSiteSpec("Static", "data") { Bindings = [new IisBindingSpec("http")] }] };
        Assert.DoesNotContain(BuildOk(NewProject(p => p with { Iis = iis })).Diagnostics, d => d.Code == IisBuildCodes.IisNeedsHostingBundle);
    }

    [Fact]
    public void Authoring_rejects_a_property_reference_in_a_literal_column_and_a_bad_password_property()
    {
        var bad = new IisItemSpec("i1", "c1", IisItemKind.Site, "[NAME]") { PhysicalPath = "[INSTALLDIR]x", Bindings = "http|*|80||||0" };
        Assert.Contains(NativeCustomActions.Validate(new NativeCustomActionSpecs { IisItems = [bad] }), m => m.Contains("Name", StringComparison.Ordinal));

        var pool = new IisItemSpec("i2", "c1", IisItemKind.Pool, "P") { Identity = "SpecificUser", Account = "a\\b", PasswordProperty = "not valid" };
        var ex = Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { IisItems = [pool] }, new FileInfo(typeof(IisBuildTests).Assembly.Location)));
        Assert.Contains("password", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_password_cannot_be_part_of_the_table_for_a_built_in_identity()
    {
        var pool = new IisItemSpec("i2", "c1", IisItemKind.Pool, "P") { Identity = "LocalService", PasswordProperty = "X" };
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { IisItems = [pool] }, new FileInfo(typeof(IisBuildTests).Assembly.Location)));
    }

    [NativeCaFact]
    public void Settings_become_config_rows_after_their_site()
    {
        var iis = new IisSpec
        {
            Sites =
            [
                new IisSiteSpec("Acme", "data")
                {
                    Bindings = [new IisBindingSpec("http")],
                    Settings = new IisWebSettings
                    {
                        AnonymousAuthentication = false,
                        DefaultDocuments = ["a.html", "b.html"],
                        MaxUrl = 4096,
                        Modules = [new IisModuleSpec("Audit", "Acme.Audit, Acme")],
                        RewriteRules =
                        [
                            new IisRewriteRuleSpec("Https", "(.*)|x")
                            {
                                Action = "redirect", To = "https://{HTTP_HOST}/{R:1}", Conditions = [new IisRewriteConditionSpec("{HTTPS}", "^OFF$")],
                            },
                        ],
                    },
                },
            ],
            Applications = [new IisApplicationSpec("Acme", "/api", "data") { Settings = new IisWebSettings { WindowsAuthentication = true } }],
        };
        var result = BuildOk(NewProject(p => p with { Iis = iis }));
        Assert.Contains(result.Diagnostics, d => d.Code == IisBuildCodes.IisRewriteModule);
        var rows = Query(result.OutputPath!, "SELECT `Kind`, `Name`, `Path`, `Section`, `Setting` FROM `InstalloIis` WHERE `Kind` = 'Config'", 5);
        Assert.Equal(7, rows.Count);
        Assert.Contains(rows, r => r[3] == "system.webServer/security/authentication/anonymousAuthentication" && r[4] == "set||enabled=false" && r[2] is null);
        Assert.Contains(rows, r => r[3] == "system.webServer/security/requestFiltering" && r[4] == "set|requestLimits|maxUrl=4096");
        var documents = rows.Where(r => r[3] == "system.webServer/defaultDocument").Select(r => r[4]).ToList();
        Assert.Equal(["add|files|add|first|value=b.html", "add|files|add|first|value=a.html"], documents);
        Assert.Contains(rows, r => r[4] == "add||add|end|name=Audit|type=Acme.Audit, Acme");
        Assert.Contains(rows, r => r[3] == "system.webServer/rewrite/rules" && r[4] ==
            "add||rule|end|name=Https|stopProcessing=false|match/url=(.*)%7Cx|match/ignoreCase=true|action/type=Redirect|action/url=https://{HTTP_HOST}/{R:1}" +
            "|action/appendQueryString=true|action/redirectType=Permanent|conditions/#0/input={HTTPS}|conditions/#0/pattern=^OFF$|conditions/#0/negate=false");
        Assert.Contains(rows, r => r[1] == "Acme" && r[2] == "/api" && r[4] == "set||enabled=true");
    }

    [Fact]
    public void A_config_row_needs_a_section_and_a_setting()
    {
        var row = new IisItemSpec("i1", "c1", IisItemKind.Config, "Acme") { Section = "system.webServer/urlCompression", Setting = "drop|x" };
        var ex = Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { IisItems = [row] }, new FileInfo(typeof(IisBuildTests).Assembly.Location)));
        Assert.Contains("set|", ex.Message, StringComparison.Ordinal);
        Assert.Equal("a%25b%7Cc", IisSettingText.Escape("a%b|c"));
    }
}
