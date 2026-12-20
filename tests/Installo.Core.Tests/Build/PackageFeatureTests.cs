using System.Text;
using Installo.Core.Build;
using Installo.Core.Build.CustomActions;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Build.Permissions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Build;

/// <summary>A fact that is skipped, with a clear reason, when the native x64 DLLs have not been built.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class BothNativeDllsFactAttribute : FactAttribute
{
    public BothNativeDllsFactAttribute()
    {
        if (NativeCustomActions.FindDll("x64") is null || EmbeddedUiLocator.FindDll("x64") is null)
        {
            Skip = "The native x64 DLLs are not built. Run src\\Native\\CustomActions\\build-native.ps1 and src\\Native\\EmbeddedUi\\build-native.ps1.";
        }
    }
}

/// <summary>Skips a test when the native custom action DLL for x64 is not built.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeCaFactAttribute : FactAttribute
{
    public NativeCaFactAttribute()
    {
        if (NativeCustomActions.FindDll("x64") is null)
        {
            Skip = "The native custom action DLL (x64) is not built. Run src\\Native\\CustomActions\\build-native.ps1.";
        }
    }
}

/// <summary>UI style, license, native custom actions, permissions and shortcuts in the built package.</summary>
public sealed class PackageFeatureTests(ITestOutputHelper output) : BuildTestBase
{
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private string WriteProjectFile(string name, string content)
    {
        var path = Path.Combine(Project, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return name;
    }

    private string WriteLogo()
    {
        var path = Path.Combine(Project, "brand", "logo.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Convert.FromBase64String(Png));
        return @"brand\logo.png";
    }

    private static ServiceSpec Service(string name, string account = "NT SERVICE\\Svc", string? password = null) =>
        new(name, name, null, "Tool.exe", null, account, password, ServiceStart.Auto, []);

    // ---------------------------------------------------------------- UI

    [Fact]
    public void ClassicStyle_WritesDialogsOnly()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.True(MsiHasTable(msi, "Dialog"));
        Assert.False(MsiHasTable(msi, "MsiEmbeddedUI"));
        Assert.DoesNotContain("ARPNOMODIFY", Properties(msi).Keys);
    }

    [Fact]
    public void NoneStyle_WritesNoDialogsAndSetsArpNoModify()
    {
        var msi = BuildOk(NewProject(p => p with { Ui = new UiSpec(UiStyle.None) })).OutputPath!;
        Assert.False(MsiHasTable(msi, "Dialog"));
        Assert.False(MsiHasTable(msi, "Control"));
        Assert.False(MsiHasTable(msi, "MsiEmbeddedUI"));
        Assert.Equal("1", Properties(msi)["ARPNOMODIFY"]);
    }

    [Fact]
    public void DefaultDirProperty_IsTheFormattedTemplate()
    {
        Assert.Equal(@"[ProgramFiles64Folder]Test Co\Test App\", Properties(BuildOk(NewProject()).OutputPath!)["INSTALLO_DEFAULT_DIR"]);
        var perUser = NewProject(p => p with { Scope = InstallScope.PerUser });
        Assert.Equal(@"[LocalAppDataFolder]Programs\Test Co\Test App\", Properties(BuildOk(perUser).OutputPath!)["INSTALLO_DEFAULT_DIR"]);
    }

    [Fact]
    public void LaunchAfterInstall_PointsAtTheFileKeyAndLaunchesIt()
    {
        var msi = BuildOk(NewProject(p => p with { Ui = new UiSpec(UiStyle.Classic, LaunchAfterInstall: "Tool.exe") })).OutputPath!;
        var key = FileRow(msi, "Tool.exe")[0];
        Assert.Equal($"[#{key}]", Properties(msi)["INSTALLO_LAUNCH_TARGET"]);
        var action = Query(msi, "SELECT `Type`, `Source`, `Target` FROM `CustomAction` WHERE `Action` = 'InstalloLaunchApp'", 3);
        Assert.Single(action);
        Assert.Equal("226", action[0][0]);
        Assert.Equal("INSTALLDIR", action[0][1]);
        Assert.Equal($"\"[#{key}]\"", action[0][2]);
    }

    [Fact]
    public void LaunchAfterInstall_NotPackaged_IsAnError()
    {
        var result = Build(NewProject(p => p with { Ui = new UiSpec(UiStyle.Classic, LaunchAfterInstall: "missing.exe") }));
        Assert.Contains(Errors(result), d => d.Code == BuildCodes.UnresolvedReference && d.Message.Contains("launchAfterInstall"));
    }

    [Fact]
    public void ModernStyle_OnArm64WithoutAnArm64Handler_FallsBackToClassicWithAWarning()
    {
        if (EmbeddedUiLocator.FindDll("arm64") is not null)
        {
            return; // an arm64 handler exists on this machine, so there is no fallback to observe
        }

        var arm = Build(NewProject(p => p with { Platform = Platform.Arm64, Ui = new UiSpec(UiStyle.Modern) }));
        Assert.Contains(arm.Diagnostics, d => d.Code == BuildCodes.EmbeddedUiFallback && d.Severity == Severity.Warning);
        Assert.True(arm.Success, string.Join(Environment.NewLine, arm.Diagnostics));
        Assert.False(MsiHasTable(arm.OutputPath!, "MsiEmbeddedUI"));
        Assert.True(MsiHasTable(arm.OutputPath!, "Dialog"));
    }

    // EmbeddedUiLocator_UsesTheEnvironmentOverrideFirst lives in ProcessEnvironmentTests: it changes a process-wide variable.

    [BothNativeDllsFact]
    public void ModernStyle_AddsEmbeddedUiRowsWithLogoAndLicense()
    {
        var logo = WriteLogo();
        WriteProjectFile("LICENSE.md", "# License\n\n- one\n");
        var project = NewProject(p => p with
        {
            Product = p.Product with { License = "LICENSE.md" },
            Ui = new UiSpec(UiStyle.Modern, logo),
        });
        var msi = BuildOk(project).OutputPath!;

        var rows = Query(msi, "SELECT `MsiEmbeddedUI`, `FileName`, `Attributes`, `MessageFilter` FROM `MsiEmbeddedUI`", 4);
        var dll = rows.Single(r => r[1] == EmbeddedUiRows.DllFileName);
        Assert.Equal("3", dll[2]);
        Assert.Equal(EmbeddedUiRows.MessageFilter.ToString(), dll[3]);
        Assert.Contains(rows, r => r[1] == "logo.png" && r[2] == "0");
        Assert.Contains(rows, r => r[1] == "license.rtf" && r[2] == "0");
        Assert.True(MsiHasTable(msi, "Dialog"), "the classic dialogs stay as the fallback");
        Assert.Contains(@"\b\fs36 License\b0", ReadStream(msi, "MsiEmbeddedUI", "FileName", "license.rtf"));
        Assert.Equal(Convert.FromBase64String(Png).Length, ReadStream(msi, "MsiEmbeddedUI", "FileName", "logo.png", Encoding.Latin1).Length);
    }

    [BothNativeDllsFact]
    public void ModernStyle_AnIcoLogoIsConvertedToPng_AndAnUnsupportedTypeListsTheSupportedOnes()
    {
        var png = Convert.FromBase64String(Png);
        using var ico = new MemoryStream();
        using (var w = new BinaryWriter(ico, Encoding.UTF8, leaveOpen: true))
        {
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)1);
            w.Write((byte)1);
            w.Write((byte)1);
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)32);
            w.Write(png.Length);
            w.Write(22);
            w.Write(png);
        }

        Directory.CreateDirectory(Path.Combine(Project, "brand"));
        File.WriteAllBytes(Path.Combine(Project, "brand", "logo.ico"), ico.ToArray());
        File.WriteAllText(Path.Combine(Project, "brand", "logo.gif"), "gif");

        var msi = BuildOk(NewProject(p => p with { Product = p.Product with { Icon = @"brand\logo.ico" }, Ui = new UiSpec(UiStyle.Modern, @"brand\logo.ico") })).OutputPath!;
        Assert.StartsWith("\u0089PNG", ReadStream(msi, "MsiEmbeddedUI", "FileName", "logo.png", Encoding.Latin1), StringComparison.Ordinal);
        // the product icon travels as it is, for the window and the taskbar of the installer
        Assert.Equal(ico.Length, ReadStream(msi, "MsiEmbeddedUI", "FileName", "icon.ico", Encoding.Latin1).Length);

        var gif = Build(NewProject(p => p with { Ui = new UiSpec(UiStyle.Modern, @"brand\logo.gif") }), "gif.msi");
        var error = Assert.Single(Errors(gif), d => d.Code == BuildCodes.InvalidUiResource);
        Assert.Contains(".ico", error.Message);
        Assert.Contains(".bmp", error.Message);
    }

    [BothNativeDllsFact]
    public void Languages_EmbedOneStringsResourcePerLanguageAndAListInOneMsi()
    {
        var project = NewProject(p => p with
        {
            Product = p.Product with { Language = 1031 },
            Ui = new UiSpec(UiStyle.Modern)
            {
                Languages = ["de", "en", "he", "ar"],
                Strings = new Dictionary<string, IReadOnlyDictionary<string, string>> { ["de"] = new Dictionary<string, string> { ["Eui.WelcomeTitle"] = "Hallo %PRODUCT%" } },
            },
        });
        var msi = BuildOk(project).OutputPath!;

        var names = Query(msi, "SELECT `FileName` FROM `MsiEmbeddedUI`", 1).Select(r => r[0]).ToList();
        Assert.Contains("languages.txt", names);
        Assert.Equal(["de", "en", "he", "ar"], ReadStream(msi, "MsiEmbeddedUI", "FileName", "languages.txt", Encoding.UTF8).Split('\n', StringSplitOptions.RemoveEmptyEntries));
        foreach (var culture in new[] { "de", "en", "he", "ar" })
        {
            Assert.Contains($"strings.{culture}.txt", names);
        }

        Assert.DoesNotContain("strings.txt", names);
        var de = ReadStream(msi, "MsiEmbeddedUI", "FileName", "strings.de.txt", Encoding.UTF8);
        Assert.Contains("_Rtl=0", de);
        Assert.Contains("WelcomeTitle=Hallo %PRODUCT%", de);
        Assert.Contains("Next=", de);
        var ar = ReadStream(msi, "MsiEmbeddedUI", "FileName", "strings.ar.txt", Encoding.UTF8);
        Assert.Contains("_Rtl=1", ar);
        Assert.Contains("_Rtl=1", ReadStream(msi, "MsiEmbeddedUI", "FileName", "strings.he.txt", Encoding.UTF8));
        Assert.DoesNotContain("Next=", ReadStream(msi, "MsiEmbeddedUI", "FileName", "strings.en.txt", Encoding.UTF8));

        // The product is German: language property, and the classic fallback dialogs in German.
        Assert.Equal("1031", Query(msi, "SELECT `Value` FROM `Property` WHERE `Property` = 'ProductLanguage'", 1).Single()[0]);
        Assert.Contains("Weiter", Query(msi, "SELECT `Text` FROM `Control` WHERE `Dialog_` = 'WelcomeDlg' AND `Control` = 'Next'", 1).Single()[0]);
    }

    [BothNativeDllsFact]
    public void OneNonNativeLanguage_WritesAFullStringsResource_AndEnglishWritesNone()
    {
        var ru = BuildOk(NewProject(p => p with { Product = p.Product with { Language = 1049 }, Ui = new UiSpec(UiStyle.Modern) })).OutputPath!;
        var text = ReadStream(ru, "MsiEmbeddedUI", "FileName", "strings.txt", Encoding.UTF8);
        Assert.Contains("_Base=en", text);
        Assert.Contains("WelcomeText=", text);

        var en = BuildOk(NewProject(p => p with { Ui = new UiSpec(UiStyle.Modern) }), "en.msi").OutputPath!;
        Assert.DoesNotContain("strings.txt", Query(en, "SELECT `FileName` FROM `MsiEmbeddedUI`", 1).Select(r => r[0]));
        Assert.DoesNotContain("languages.txt", Query(en, "SELECT `FileName` FROM `MsiEmbeddedUI`", 1).Select(r => r[0]));
    }

    [Fact]
    public void ClassicStyle_WithSeveralLanguages_WarnsThatOnlyTheDefaultIsUsed()
    {
        var project = NewProject(p => p with { Ui = new UiSpec(UiStyle.Classic) { Languages = ["en", "de"] } });
        var result = Build(project);
        Assert.Contains(result.Diagnostics, d => d.Code == LanguageBuildCodes.ClassicUsesDefaultLanguage);
    }

    [Fact]
    public void License_RtfIsUsedAsIs_MarkdownAndTextAreConverted()
    {
        WriteProjectFile("l.rtf", @"{\rtf1 plain}");
        var rtf = BuildOk(NewProject(p => p with { Product = p.Product with { License = "l.rtf" } })).OutputPath!;
        Assert.Equal(@"{\rtf1 plain}", ReadStream(rtf, "Binary", "Name", "InstalloLicenseRtf"));

        WriteProjectFile("l.md", "# Hi\n\ntext é {x}");
        var md = BuildOk(NewProject(p => p with { Product = p.Product with { License = "l.md" } }), "md.msi").OutputPath!;
        var text = ReadStream(md, "Binary", "Name", "InstalloLicenseRtf");
        Assert.Contains(@"\fs36 Hi", text);
        Assert.Contains(@"text \u233? \{x\}", text);

        WriteProjectFile("l.txt", "a\nb");
        var txt = BuildOk(NewProject(p => p with { Product = p.Product with { License = "l.txt" } }), "txt.msi").OutputPath!;
        Assert.Contains(@"\pard a\par", ReadStream(txt, "Binary", "Name", "InstalloLicenseRtf"));

        WriteProjectFile("l.docx", "x");
        var bad = Build(NewProject(p => p with { Product = p.Product with { License = "l.docx" } }));
        Assert.Contains(Errors(bad), d => d.Code == BuildCodes.InvalidUiResource);
        var missing = Build(NewProject(p => p with { Product = p.Product with { License = "nope.md" } }));
        Assert.Contains(Errors(missing), d => d.Code == BuildCodes.InvalidUiResource);
    }

    private static string ReadStream(string msi, string table, string keyColumn, string key, Encoding? encoding = null)
    {

        using var db = MsiDatabase.OpenReadOnly(msi);
        foreach (var record in db.Query($"SELECT `{keyColumn}`, `Data` FROM `{table}` WHERE `{keyColumn}` = ?", key))
        {
            using (record)
            {
                return (encoding ?? Encoding.ASCII).GetString(record.ReadStream(2));
            }
        }

        throw new InvalidOperationException($"No {table} row {key}");
    }

    // ---------------------------------------------------------------- native custom actions

    [Fact]
    public void NoNativeFeature_AddsNoCustomTablesAndOnlyTheInheritInstallDirAction()
    {
        // A major upgrade package embeds the DLL for the action that proposes the folder of the installed version (when the DLL is built),
        // but no feature table and no scheduler, rollback, execute or commit action.
        var msi = BuildOk(NewProject()).OutputPath!;
        var actions = Query(msi, "SELECT `Action` FROM `CustomAction` WHERE `Source` = '" + NativeCustomActions.BinaryName + "'", 1);
        Assert.All(actions, a => Assert.Equal(NativeCustomActions.InheritInstallDirAction, a[0]));
        Assert.False(MsiHasTable(msi, "InstalloFirewall"));
        Assert.False(MsiHasTable(msi, "MsiLockPermissionsEx"));
    }

    [NativeCaFact]
    public void Firewall_ProgramRuleUsesTheProgramComponent_PortRuleGetsADedicatedComponent()
    {
        var project = NewProject(p => p with
        {
            Firewall =
            [
                new FirewallSpec("Test Tool in", Program: "Tool.exe", Profiles: "domain,private"),
                new FirewallSpec("Test web", Port: "8080,9000-9010", Protocol: "tcp", RemoteAddresses: "LocalSubnet"),
            ],
        });
        var msi = BuildOk(project).OutputPath!;

        var file = FileRow(msi, "Tool.exe");
        var rules = Query(msi, "SELECT `Name`, `Component_`, `Program`, `Port`, `Protocol`, `Direction`, `Action`, `Profiles`, `RemoteAddresses` FROM `InstalloFirewall`", 9);
        var program = rules.Single(r => r[0] == "Test Tool in");
        Assert.Equal(file[1], program[1]);
        Assert.Equal($"[#{file[0]}]", program[2]);
        Assert.Equal("Domain,Private", program[7]);
        var port = rules.Single(r => r[0] == "Test web");
        Assert.Equal("8080,9000-9010", port[3]);
        Assert.Equal("TCP|In|Allow|All|LocalSubnet", string.Join("|", port[4], port[5], port[6], port[7], port[8]));

        var component = Query(msi, "SELECT `Component`, `KeyPath`, `Attributes` FROM `Component` WHERE `Component` = '" + port[1] + "'", 3).Single();
        Assert.Equal("260", component[2]);
        Assert.Contains(Query(msi, "SELECT `Registry`, `Root`, `Component_` FROM `Registry`", 3), r => r[0] == component[1] && r[1] == "2" && r[2] == component[0]);
        Assert.Contains(Query(msi, "SELECT `Feature_`, `Component_` FROM `FeatureComponents`", 2), r => r[0] == "Main" && r[1] == component[0]);

        AssertNativeScaffold(msi, "Firewall");
    }

    [NativeCaFact]
    public void Firewall_BlockIcmpAndServiceRulesReachTheTable()
    {
        var project = NewProject(p => p with
        {
            Firewall =
            [
                new FirewallSpec("Test ping", Protocol: "icmpv4", Action: "block", IcmpTypes: "8:*", InterfaceTypes: "lan,remoteAccess"),
                new FirewallSpec("Test svc", Port: "443", Service: "AcmeSvc", LocalAddresses: "LocalSubnet", EdgeTraversal: true),
            ],
        });
        var msi = BuildOk(project).OutputPath!;

        var rules = Query(msi, "SELECT `Name`, `Protocol`, `Action`, `IcmpTypes`, `Service`, `LocalAddresses`, `InterfaceTypes`, `EdgeTraversal` FROM `InstalloFirewall`", 8);
        Assert.Equal("ICMPv4|Block|8:*|||Lan,RemoteAccess|No", string.Join("|", rules.Single(r => r[0] == "Test ping")[1..]));
        Assert.Equal("TCP|Allow||AcmeSvc|LocalSubnet|All|Yes", string.Join("|", rules.Single(r => r[0] == "Test svc")[1..]));
    }

    private static void AssertNativeScaffold(string msi, string feature)
    {
        var actions = Query(msi, "SELECT `Action`, `Type`, `Source`, `Target` FROM `CustomAction`", 4);
        Assert.Contains(actions, a => a[0] == $"Installo{feature}Schedule" && a[1] == "1" && a[2] == NativeCustomActions.BinaryName);
        Assert.Contains(actions, a => a[0] == $"Installo{feature}Exec" && a[1] == "11265");
        Assert.Contains(actions, a => a[0] == $"Installo{feature}Rollback" && a[1] == "11521");
        Assert.Contains(actions, a => a[0] == NativeCustomActions.CommitAction);
        var sequence = Query(msi, "SELECT `Action`, `Condition`, `Sequence` FROM `InstallExecuteSequence`", 3);
        Assert.Contains(sequence, s => s[0] == $"Installo{feature}Schedule" && s[1] is null);
        Assert.Contains(sequence, s => s[0] == $"Installo{feature}Exec" && s[1] == $"Installo{feature}Exec<>\"\"");
        Assert.Contains(Query(msi, "SELECT `Name` FROM `Binary`", 1), b => b[0] == NativeCustomActions.BinaryName);
        Assert.True(MsiHasTable(msi, $"Installo{feature}"));
        Assert.NotEmpty(Query(msi, $"SELECT `Column` FROM `_Validation` WHERE `Table` = 'Installo{feature}'", 1));
    }

    [NativeCaFact]
    public void Firewall_Errors()
    {
        var project = NewProject(p => p with
        {
            Firewall =
            [
                new FirewallSpec("a", Program: "missing.exe"),
                new FirewallSpec("b"),
                new FirewallSpec("c", Port: "80", Protocol: "any"),
                new FirewallSpec("d", Port: "http"),
                new FirewallSpec("e", Port: "80", Profiles: "work"),
            ],
        });
        var errors = Errors(Build(project));
        Assert.Equal(5, errors.Length);
        Assert.Contains(errors, d => d.Code == BuildCodes.UnresolvedReference);
        Assert.Equal(4, errors.Count(d => d.Code == BuildCodes.InvalidNativeAction));
    }

    [NativeCaFact]
    public void UrlReservation_DefaultsToTheFirstServiceAccount_AndServiceRightIsAutomatic()
    {
        var project = NewProject(p => p with
        {
            Services = [Service("Zeta", @"CONTOSO\zeta", "[SVC_PASSWORD]"), Service("Alpha", @"NT SERVICE\Alpha"), Service("Local", "LocalSystem"), Service("Gmsa", @"CONTOSO\gmsa$")],
            UrlReservations = [new UrlReservationSpec("http://+:8080/"), new UrlReservationSpec("https://+:8443/", "BUILTIN\\Users")],
        });
        var msi = BuildOk(project).OutputPath!;

        var urls = Query(msi, "SELECT `Url`, `Account`, `Rights`, `Component_` FROM `InstalloUrlAcl`", 4);
        Assert.Equal(SddlBuilder.ServiceSid("Alpha"), urls.Single(u => u[0] == "http://+:8080/")[1]);
        Assert.Equal("BUILTIN\\Users", urls.Single(u => u[0] == "https://+:8443/")[1]);
        Assert.All(urls, u => Assert.Equal("Listen", u[2]));
        Assert.Single(urls.Select(u => u[3]).Distinct());

        var right = Assert.Single(Query(msi, "SELECT `Account`, `Privilege`, `Component_` FROM `InstalloServiceRight`", 3));
        Assert.Equal(@"CONTOSO\zeta", right[0]);
        Assert.Equal("SeServiceLogonRight", right[1]);
        var exeComponent = FileRow(msi, "Tool.exe")[1];
        Assert.Equal(exeComponent, right[2]);
        AssertNativeScaffold(msi, "UrlAcl");
        AssertNativeScaffold(msi, "ServiceRight");
    }

    [NativeCaFact]
    public void UrlReservation_WithoutAnAccountOrWithABadUrl_IsAnError()
    {
        var result = Build(NewProject(p => p with { UrlReservations = [new UrlReservationSpec("http://+:80/"), new UrlReservationSpec("nope")] }));
        Assert.Equal(2, Errors(result).Count(d => d.Code == BuildCodes.InvalidNativeAction));
    }

    [NativeCaFact]
    public void ScheduledTask_ReadsTheXmlFile()
    {
        const string xml = "<?xml version=\"1.0\" encoding=\"UTF-16\"?><Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions><Exec><Command>C:\\Program Files\\Acme\\Tool.exe</Command></Exec></Actions></Task>";
        WriteProjectFile(@"tasks\updater.xml", xml);
        var project = NewProject(p => p with { ScheduledTasks = [new ScheduledTaskModel(@"Acme\Updater", @"tasks\updater.xml")] });
        var msi = BuildOk(project).OutputPath!;
        var task = Query(msi, "SELECT `TaskPath`, `Definition`, `Component_` FROM `InstalloScheduledTask`", 3).Single();
        Assert.Equal(@"\Acme\Updater", task[0]);
        Assert.Equal(xml, task[1]);
        Assert.StartsWith("c_tasks_", task[2]);
        AssertNativeScaffold(msi, "ScheduledTask");
        Assert.Contains(Query(msi, "SELECT `Action`, `Sequence` FROM `InstallExecuteSequence`", 2), s => s[0] == "InstalloScheduledTaskSchedule" && s[1] == "5950");

        var missing = Build(NewProject(p => p with { ScheduledTasks = [new ScheduledTaskModel(@"\A\B", "nope.xml")] }));
        Assert.Contains(Errors(missing), d => d.Code == BuildCodes.InvalidNativeAction);
        WriteProjectFile("bad.xml", "<Task>");
        var bad = Build(NewProject(p => p with { ScheduledTasks = [new ScheduledTaskModel(@"\A\B", "bad.xml")] }));
        Assert.Contains(Errors(bad), d => d.Code == BuildCodes.InvalidNativeAction);
    }

    [NativeCaFact]
    public void ConfigEdits_UseTheComponentAndFileKeyOfTheEditedFile()
    {
        WriteProjectFile(@"app\app.config", "<configuration><a b=\"1\"/></configuration>");
        var project = NewProject(p => p with
        {
            ConfigEdits =
            [
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/Logging/Level", "Debug"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/Port", "8080", "number"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/Db", "[DB_SERVER]"),
                new ConfigEditSpec("app.config", ConfigFormat.Xml, "/configuration/a/@b", "2"),
            ],
        });
        var msi = BuildOk(project).OutputPath!;

        var files = Query(msi, "SELECT `File`, `Component_`, `FileName` FROM `File`", 3);
        var json = files.Single(f => f[2]!.EndsWith("config.json", StringComparison.Ordinal));
        var xml = files.Single(f => f[2]!.EndsWith("app.config", StringComparison.Ordinal));
        var jsonRows = Query(msi, "SELECT `File`, `Pointer`, `Value`, `ValueType`, `Component_` FROM `InstalloJsonEdit`", 5);
        Assert.Equal(3, jsonRows.Count);
        Assert.All(jsonRows, r =>
        {
            Assert.Equal($"[#{json[0]}]", r[0]);
            Assert.Equal(json[1], r[4]);
        });
        Assert.Contains(jsonRows, r => r[1] == "/Port" && r[2] == "8080" && r[3] == "Number");
        var xmlRow = Query(msi, "SELECT `File`, `XPath`, `Value`, `Component_` FROM `InstalloXmlEdit`", 4).Single();
        Assert.Equal($"[#{xml[0]}]", xmlRow[0]);
        Assert.Equal(xml[1], xmlRow[3]);
        AssertNativeScaffold(msi, "JsonEdit");
        AssertNativeScaffold(msi, "XmlEdit");
    }

    [NativeCaFact]
    public void ConfigEdits_ActionAndNamespacesReachTheTables()
    {
        WriteProjectFile(@"app\app.config", "<configuration><a b=\"1\"/></configuration>");
        var project = NewProject(p => p with
        {
            ConfigEdits =
            [
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/Urls", "http://x", Action: "add"),
                new ConfigEditSpec("app.config", ConfigFormat.Xml, "/p:configuration/p:a", "", Action: "remove",
                    Namespaces: new Dictionary<string, string> { ["p"] = "urn:a", ["q"] = "urn:b" }),
            ],
        });
        var msi = BuildOk(project).OutputPath!;

        Assert.Equal("Add", Query(msi, "SELECT `Action` FROM `InstalloJsonEdit`", 1).Single()[0]);
        var xml = Query(msi, "SELECT `Action`, `Namespaces` FROM `InstalloXmlEdit`", 2).Single();
        Assert.Equal("Remove", xml[0]);
        Assert.Equal("p=urn:a;q=urn:b", xml[1]);
    }

    [NativeCaFact]
    public void ConfigEdits_Errors()
    {
        var project = NewProject(p => p with
        {
            ConfigEdits =
            [
                new ConfigEditSpec("missing.json", ConfigFormat.Json, "/a", "b"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "a", "b"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/a", "x", "number"),
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/a", "x", "weird"),
            ],
        });
        var errors = Errors(Build(project));
        Assert.Contains(errors, d => d.Code == BuildCodes.UnresolvedReference);
        Assert.Contains(errors, d => d.Code == BuildCodes.InvalidNativeAction && d.Message.Contains("weird"));
    }

    [Fact]
    public void NativeFeature_WithoutTheDll_IsAnError()
    {
        if (NativeCustomActions.FindDll("arm64") is not null)
        {
            return; // an arm64 DLL exists on this machine
        }

        var project = NewProject(p => p with
        {
            Platform = Platform.Arm64,
            Firewall = [new FirewallSpec("x", Port: "80")],
        });
        Assert.Contains(Errors(Build(project)), d => d.Code == BuildCodes.NativeDllMissing);
    }

    // ---------------------------------------------------------------- permissions

    private static string[] FileRow(string msi, string suffix) =>
        Query(msi, "SELECT `File`, `Component_`, `FileName` FROM `File`", 3).Single(f => f[2]!.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))!;

    private static string Sddl(string msi, string table, string lockObject) =>
        Query(msi, $"SELECT `SDDLText` FROM `MsiLockPermissionsEx` WHERE `Table` = '{table}' AND `LockObject` = '{lockObject}'", 1).Single()[0]!;

    [Fact]
    public void Permissions_OnFilesFoldersRegistryAndServices_WriteSddlRows()
    {
        var project = NewProject(p => p with
        {
            Services = [Service("Svc")],
            Registry = [new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "Version", "1", RegistryValueType.String)],
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Path, "[INSTALLDIR]logs", new Dictionary<string, string> { ["Users"] = "modify", [@"NT SERVICE\Svc"] = "full" }),
                new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Path, "readme.txt", new Dictionary<string, string> { ["Everyone"] = "read" }),
                new PermissionSpec(PermissionTarget.Registry, @"HKLM\Software\Test Co\Test App", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Registry, @"HKLM\Software\Other", new Dictionary<string, string> { ["Users"] = "modify" }),
                new PermissionSpec(PermissionTarget.Service, "Svc", new Dictionary<string, string> { ["Users"] = "start-stop" }),
            ],
        });
        var result = BuildOk(project);
        var msi = result.OutputPath!;
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Warning && d.Code != BuildCodes.NeedsAdmin && d.Code != BuildCodes.ServicePasswordInClear);

        var svcSid = SddlBuilder.ServiceSid("Svc");
        Assert.Equal($"D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;BU)(A;OICI;FA;;;{svcSid})", Sddl(msi, "CreateFolder", "dir_logs"));

        // existing folder with files: the Directory id, CreateFolder row in a file component
        Assert.Equal("D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FRFX;;;BU)", Sddl(msi, "CreateFolder", "dir_data"));
        Assert.Contains(Query(msi, "SELECT `Directory_` FROM `CreateFolder`", 1), r => r[0] == "dir_data");

        // new empty folder: dedicated component whose key path is the folder itself
        var logsComponent = Query(msi, "SELECT `Component_` FROM `CreateFolder` WHERE `Directory_` = 'dir_logs'", 1).Single()[0]!;
        var component = Query(msi, $"SELECT `Directory_`, `KeyPath` FROM `Component` WHERE `Component` = '{logsComponent}'", 2).Single();
        Assert.Equal("dir_logs", component[0]);
        Assert.Null(component[1]);
        Assert.Equal("INSTALLDIR", Query(msi, "SELECT `Directory_Parent` FROM `Directory` WHERE `Directory` = 'dir_logs'", 1).Single()[0]);

        var readmeKey = FileRow(msi, "readme.txt")[0]!;
        Assert.Equal("D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;WD)", Sddl(msi, "File", readmeKey));

        var regRows = Query(msi, "SELECT `LockObject`, `SDDLText` FROM `MsiLockPermissionsEx` WHERE `Table` = 'Registry'", 2);
        Assert.Equal(2, regRows.Count);
        Assert.Contains(regRows, r => r[1] == "D:(A;CI;KA;;;SY)(A;CI;KA;;;BA)(A;CI;KR;;;BU)");
        Assert.Contains(regRows, r => r[1] == "D:(A;CI;KA;;;SY)(A;CI;KA;;;BA)(A;CI;KRKWSD;;;BU)");
        var existing = Query(msi, "SELECT `Registry` FROM `Registry` WHERE `Name` = 'Version'", 1).Single()[0];
        Assert.Contains(regRows, r => r[0] == existing);
        Assert.Contains(Query(msi, "SELECT `Registry`, `Name`, `Value` FROM `Registry`", 3), r => r[1] == "+" && r[2] is null);

        var serviceRow = Query(msi, "SELECT `ServiceInstall` FROM `ServiceInstall`", 1).Single()[0]!;
        Assert.Equal("D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;CCLCSWRPWPLOCRRC;;;BU)", Sddl(msi, "ServiceInstall", serviceRow));
        Assert.Equal(6, Query(msi, "SELECT `MsiLockPermissionsEx` FROM `MsiLockPermissionsEx`", 1).Count);
    }

    [Fact]
    public void Permissions_ForTheSameObject_AreMerged()
    {
        var project = NewProject(p => p with
        {
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Path, "[INSTALLDIR]data", new Dictionary<string, string> { [@"CONTOSO\ops"] = "modify" }),
            ],
        });
        var msi = BuildOk(project).OutputPath!;
        Assert.Equal(@"D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;<CONTOSO\ops>)(A;OICI;FRFX;;;BU)", Sddl(msi, "CreateFolder", "dir_data"));
    }

    [Fact]
    public void Permissions_Errors()
    {
        var project = NewProject(p => p with
        {
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Service, "Nope", new Dictionary<string, string> { ["Users"] = "start-stop" }),
                new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string> { ["Users"] = "start-stop" }),
                new PermissionSpec(PermissionTarget.Path, "[ProgramFilesFolder]x", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Path, "..\\x", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Registry, "Software\\X", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string>()),
            ],
        });
        var errors = Errors(Build(project));
        Assert.Equal(6, errors.Count(d => d.Code == BuildCodes.InvalidPermission));
    }

    [Fact]
    public void Permissions_LintWarnings()
    {
        var project = NewProject(p => p with
        {
            Services = [Service("Sys", "LocalSystem"), Service("Safe")],
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string> { ["Everyone"] = "full" }),
                new PermissionSpec(PermissionTarget.Path, "", new Dictionary<string, string> { ["Users"] = "modify" }),
                new PermissionSpec(PermissionTarget.Path, "logs", new Dictionary<string, string> { ["Users"] = "modify" }),
            ],
        });
        var diagnostics = BuildOk(project).Diagnostics;
        Assert.Contains(diagnostics, d => d.Code == BuildCodes.PermissionEveryoneFull);
        // The install folder holds Tool.exe; "logs" is empty and "data" has no executables.
        Assert.Single(diagnostics, d => d.Code == BuildCodes.PermissionWritableProgramFiles);
        Assert.Contains(diagnostics, d => d.Code == BuildCodes.PermissionSystemServiceWritable && d.Message.Contains("'Sys'"));
        Assert.DoesNotContain(diagnostics, d => d.Code == BuildCodes.PermissionSystemServiceWritable && d.Message.Contains("'Safe'"));
    }

    private static PermissionSpec Detailed(PermissionTarget target, string name, string account, params string[] rights) =>
        new(target, name, new Dictionary<string, IReadOnlyList<string>> { [account] = rights });

    [Fact]
    public void Permissions_DetailedRights_AreCombinedIntoMasks()
    {
        var project = NewProject(p => p with
        {
            Services = [Service("Svc")],
            Permissions =
            [
                Detailed(PermissionTarget.Path, "data", "Everyone", "genericRead", "GenericWrite", "delete"),
                Detailed(PermissionTarget.Path, "extra", "Users", "readData", "execute", "readAttributes"),
                Detailed(PermissionTarget.Registry, @"HKLM\Software\Test Co\Detailed", "Users", "keyRead", "setValue", "createSubkeys"),
                Detailed(PermissionTarget.Service, "Svc", "Users", "serviceStart", "serviceStop", "serviceQueryStatus"),
            ],
        });
        var result = BuildOk(project);
        var msi = result.OutputPath!;

        Assert.Equal("D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;SDGWGR;;;WD)", Sddl(msi, "CreateFolder", "dir_data"));
        Assert.Equal("D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0xa1;;;BU)", Sddl(msi, "CreateFolder", "dir_extra"));
        var regRow = Query(msi, "SELECT `SDDLText` FROM `MsiLockPermissionsEx` WHERE `Table` = 'Registry'", 1).Single()[0];
        Assert.Equal("D:(A;CI;KA;;;SY)(A;CI;KA;;;BA)(A;CI;0x2001f;;;BU)", regRow);
        var serviceRow = Query(msi, "SELECT `ServiceInstall` FROM `ServiceInstall`", 1).Single()[0]!;
        Assert.Equal("D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;LCRPWP;;;BU)", Sddl(msi, "ServiceInstall", serviceRow));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code.StartsWith("INS303") && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Permissions_SimpleLevelsAndDetailedRights_MergeForTheSameAccount()
    {
        var project = NewProject(p => p with
        {
            Permissions =
            [
                Detailed(PermissionTarget.Path, "data", "Users", "read"),
                Detailed(PermissionTarget.Path, "data", "Users", "writeData"),
            ],
        });
        Assert.Equal("D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200ab;;;BU)", Sddl(BuildOk(project).OutputPath!, "CreateFolder", "dir_data"));
    }

    [Fact]
    public void Permissions_RawSddl_IsWrittenAsIs()
    {
        const string raw = "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)";
        const string lockedOut = "D:P(A;OICI;FRFX;;;BU)";
        var project = NewProject(p => p with
        {
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Path, "secrets", new Dictionary<string, IReadOnlyList<string>>(), raw),
                new PermissionSpec(PermissionTarget.Path, "open", new Dictionary<string, IReadOnlyList<string>>(), lockedOut),
            ],
        });
        var result = BuildOk(project);
        Assert.Equal(raw, Sddl(result.OutputPath!, "CreateFolder", "dir_secrets"));
        Assert.Equal(lockedOut, Sddl(result.OutputPath!, "CreateFolder", "dir_open"));
        var lockout = Assert.Single(result.Diagnostics, d => d.Code == BuildCodes.PermissionRawSddlLockout);
        Assert.Equal(Severity.Warning, lockout.Severity);
        Assert.Contains("'open'", lockout.Message);
        Assert.Contains("SYSTEM and Administrators", lockout.Message);
    }

    [Fact]
    public void Permissions_RawSddl_Errors()
    {
        var none = new Dictionary<string, IReadOnlyList<string>>();
        var project = NewProject(p => p with
        {
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Path, "a", new Dictionary<string, IReadOnlyList<string>> { ["Users"] = ["read"] }, "D:(A;;FA;;;SY)"),
                new PermissionSpec(PermissionTarget.Path, "b", none, "garbage"),
                new PermissionSpec(PermissionTarget.Path, "c", none, "D:(A;;FA;;;SY)"),
                new PermissionSpec(PermissionTarget.Path, "c", none, "D:(A;;FA;;;BA)"),
                new PermissionSpec(PermissionTarget.Path, "d", none, "D:(A;;FA;;;SY)"),
                Detailed(PermissionTarget.Path, "d", "Users", "read"),
            ],
        });
        Assert.Equal(4, Errors(Build(project)).Count(d => d.Code == BuildCodes.InvalidPermission));
    }

    [Fact]
    public void Permissions_DetailedRightForTheWrongTarget_ListsTheValidRights()
    {
        var project = NewProject(p => p with
        {
            Services = [Service("Svc")],
            Permissions =
            [
                Detailed(PermissionTarget.Path, "data", "Users", "setValue"),
                Detailed(PermissionTarget.Service, "Svc", "Users", "readData"),
                Detailed(PermissionTarget.Registry, @"HKLM\Software\X", "Users", "keyRead", "serviceStart"),
            ],
        });
        var errors = Errors(Build(project)).Where(d => d.Code == BuildCodes.InvalidPermission).ToList();
        Assert.Equal(3, errors.Count);
        Assert.Contains(errors, d => d.Message.Contains("'setValue'") && d.Message.Contains("readData") && d.Message.Contains("genericAll"));
        Assert.Contains(errors, d => d.Message.Contains("'readData'") && d.Message.Contains("serviceStart"));
        Assert.Contains(errors, d => d.Message.Contains("'serviceStart'") && d.Message.Contains("setValue"));
    }

    [Theory]
    [InlineData("genericAll")]
    [InlineData("genericWrite")]
    [InlineData("writeData")]
    [InlineData("appendData")]
    [InlineData("delete")]
    [InlineData("changePermissions")]
    [InlineData("takeOwnership")]
    [InlineData("modify")]
    [InlineData("full")]
    public void Permissions_TamperingRightsOnProgramFilesWithExecutables_Warn(string right)
    {
        var project = NewProject(p => p with { Permissions = [Detailed(PermissionTarget.Path, "", "Users", right)] });
        Assert.Single(BuildOk(project).Diagnostics, d => d.Code == BuildCodes.PermissionWritableProgramFiles);
    }

    [Theory]
    [InlineData("readData")]
    [InlineData("execute")]
    [InlineData("genericRead")]
    [InlineData("genericExecute")]
    [InlineData("readPermissions")]
    [InlineData("read")]
    public void Permissions_ReadOnlyRightsOnProgramFiles_DoNotWarn(string right)
    {
        var project = NewProject(p => p with { Permissions = [Detailed(PermissionTarget.Path, "", "Authenticated Users", right)] });
        Assert.DoesNotContain(BuildOk(project).Diagnostics, d => d.Code.StartsWith("INS303") && d.Severity == Severity.Warning);
    }

    [Fact]
    public void Permissions_ChangingSecurityForOrdinaryGroups_Warns()
    {
        var project = NewProject(p => p with
        {
            Services = [Service("Svc")],
            Permissions =
            [
                Detailed(PermissionTarget.Path, "data", "Users", "changePermissions"),
                Detailed(PermissionTarget.Registry, @"HKLM\Software\Test Co\X", "Authenticated Users", "takeOwnership", "keyRead"),
                Detailed(PermissionTarget.Path, "logs", "Users", "full"),
                Detailed(PermissionTarget.Path, "everyone", "Everyone", "full"),
                Detailed(PermissionTarget.Path, "admins", "Administrators", "changePermissions", "takeOwnership"),
                Detailed(PermissionTarget.Path, "service", @"NT SERVICE\Svc", "full"),
            ],
        });
        var warnings = BuildOk(project).Diagnostics.Where(d => d.Severity == Severity.Warning).ToList();
        var change = warnings.Where(d => d.Code == BuildCodes.PermissionChangeSecurity).ToList();
        Assert.Equal(3, change.Count);
        Assert.Contains(change, d => d.Message.Contains("'data'") && d.Message.Contains("Users"));
        Assert.Contains(change, d => d.Message.Contains("Authenticated Users"));
        Assert.Contains(change, d => d.Message.Contains("'logs'"));
        Assert.DoesNotContain(change, d => d.Message.Contains("'everyone'") || d.Message.Contains("'admins'") || d.Message.Contains("'service'"));
        Assert.Single(warnings, d => d.Code == BuildCodes.PermissionEveryoneFull);
    }

    [Fact]
    public void Permissions_EveryoneWithGenericAll_CountsAsFullControl()
    {
        var project = NewProject(p => p with { Permissions = [Detailed(PermissionTarget.Path, "data", "Everyone", "genericAll")] });
        Assert.Contains(BuildOk(project).Diagnostics, d => d.Code == BuildCodes.PermissionEveryoneFull);
    }

    // ---------------------------------------------------------------- ICE

    [BothNativeDllsFact]
    public void FullFeaturedPackage_HasNoIceErrors()
    {
        string cub;
        try
        {
            cub = IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            output.WriteLine("SKIPPED: darice.cub not found.");
            return;
        }

        WriteProjectFile("LICENSE.md", "# License\n\ntext\n");
        WriteProjectFile(@"tasks\t.xml", "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"><Actions><Exec><Command>x</Command></Exec></Actions></Task>");
        WriteProjectFile(@"app\app.config", "<configuration><a b=\"1\"/></configuration>");
        var logo = WriteLogo();
        var project = NewProject(p => p with
        {
            Product = p.Product with { License = "LICENSE.md" },
            Ui = new UiSpec(UiStyle.Modern, logo, "Tool.exe"),
            Services = [Service("Svc"), Service("UserSvc", @"CONTOSO\svc", "[SVC_PASSWORD]")],
            Shortcuts = [new ShortcutSpec("Tool", "Tool.exe", ShortcutLocation.StartMenu), new ShortcutSpec("Tool D", "Tool.exe", ShortcutLocation.Desktop)],
            Registry = [new RegistrySpec(RegistryRoot.Hklm, @"Software\Test Co\Test App", "Version", "1", RegistryValueType.String)],
            Environment = [new EnvironmentSpec("TEST_HOME", "[INSTALLDIR]", EnvironmentAction.Set)],
            Firewall = [new FirewallSpec("Tool in", Program: "Tool.exe"), new FirewallSpec("Tool port", Port: "8080")],
            UrlReservations = [new UrlReservationSpec("http://+:8080/")],
            ScheduledTasks = [new ScheduledTaskModel(@"\Acme\T", @"tasks\t.xml")],
            ConfigEdits =
            [
                new ConfigEditSpec(@"data\config.json", ConfigFormat.Json, "/a", "b"),
                new ConfigEditSpec("app.config", ConfigFormat.Xml, "/configuration/a/@b", "2"),
            ],
            Permissions =
            [
                new PermissionSpec(PermissionTarget.Path, "[INSTALLDIR]logs", new Dictionary<string, string> { ["Users"] = "modify", [@"NT SERVICE\Svc"] = "full" }),
                new PermissionSpec(PermissionTarget.Path, "data", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Path, "readme.txt", new Dictionary<string, string> { ["Authenticated Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Registry, @"HKLM\Software\Test Co\Test App", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Registry, @"HKLM\Software\Test Co\Other", new Dictionary<string, string> { ["Users"] = "read" }),
                new PermissionSpec(PermissionTarget.Service, "Svc", new Dictionary<string, string> { ["Users"] = "start-stop" }),
                Detailed(PermissionTarget.Path, "extra", "Users", "readData", "execute", "readAttributes", "synchronize"),
                Detailed(PermissionTarget.Path, "extra", "Everyone", "genericRead", "genericWrite", "delete"),
                new PermissionSpec(PermissionTarget.Path, "secrets", new Dictionary<string, IReadOnlyList<string>>(), "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)"),
                Detailed(PermissionTarget.Registry, @"HKLM\Software\Test Co\Detailed", "Users", "keyRead", "setValue", "createSubkeys"),
                Detailed(PermissionTarget.Service, "Svc", "Authenticated Users", "serviceStart", "serviceQueryStatus"),
            ],
        });

        var result = BuildOk(project);
        foreach (var d in result.Diagnostics)
        {
            output.WriteLine("BUILD " + d);
        }

        var ice = IceValidator.Validate(result.OutputPath!, cub);
        foreach (var d in ice)
        {
            output.WriteLine("ICE " + d);
        }

        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }
}
