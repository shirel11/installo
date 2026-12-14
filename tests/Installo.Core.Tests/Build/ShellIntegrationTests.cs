using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Validation;
using Xunit.Abstractions;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for file associations, URL protocols and context menu entries.</summary>
public sealed class ShellIntegrationTests(ITestOutputHelper output) : BuildTestBase
{
    private InstalloProject Shell(InstallScope scope = InstallScope.PerMachine) => NewProject(p => p with
    {
        Scope = scope,
        FileAssociations =
        [
            new FileAssociationSpec([".tst", ".tstx"], "Test.Document", "Test document", "Tool.exe", Icon: "Tool.exe", IconIndex: 1,
                Verbs: [new ShellVerbSpec("print", "&Print", "/p \"%1\"")], ContentType: "application/x-test"),
        ],
        Protocols = [new ProtocolSpec("testapp", null, "Tool.exe")],
        ContextMenu =
        [
            new ContextMenuSpec("Open with Test", null, "Tool.exe", Icon: "Tool.exe", On: [ContextMenuTarget.AllFiles, ContextMenuTarget.Folders, ContextMenuTarget.Background],
                Extensions: [".txt"]),
        ],
    });

    private (string Msi, Dictionary<string, (string Root, string? Name, string? Value, string Component)> Rows) BuildRows(InstalloProject project)
    {
        var msi = BuildOk(project).OutputPath!;
        var rows = new Dictionary<string, (string, string?, string?, string)>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Query(msi, "SELECT `Root`, `Key`, `Name`, `Value`, `Component_` FROM `Registry`", 5))
        {
            rows[$"{r[1]}|{r[2]}"] = (r[0]!, r[2], r[3], r[4]!);
        }

        return (msi, rows);
    }

    [Theory]
    [InlineData(InstallScope.PerUser, "1")]
    [InlineData(InstallScope.PerMachine, "2")]
    [InlineData(InstallScope.Dual, "-1")]
    public void RowsAreWrittenUnderClassesOfTheScopeHive(InstallScope scope, string root)
    {
        var (_, rows) = BuildRows(Shell(scope));
        foreach (var (key, row) in rows.Where(r => r.Key.StartsWith(@"Software\Classes\", StringComparison.Ordinal)))
        {
            Assert.Equal(root, row.Root);
        }

        Assert.Contains(@"Software\Classes\Test.Document|@", rows.Keys);
    }

    [Fact]
    public void AssociationRows()
    {
        var (_, rows) = BuildRows(Shell());
        Assert.Equal("Test document", rows[@"Software\Classes\Test.Document|@"].Value);
        Assert.Equal("\"[INSTALLDIR]Tool.exe\",1", rows[@"Software\Classes\Test.Document\DefaultIcon|@"].Value);
        Assert.Equal("\"[INSTALLDIR]Tool.exe\" \"%1\"", rows[@"Software\Classes\Test.Document\shell\open\command|@"].Value);
        Assert.Equal("\"[INSTALLDIR]Tool.exe\" /p \"%1\"", rows[@"Software\Classes\Test.Document\shell\print\command|@"].Value);
        Assert.Equal("&Print", rows[@"Software\Classes\Test.Document\shell\print|@"].Value);

        // Open with candidates, never the UserChoice key and not the default value unless asked.
        Assert.Contains(@"Software\Classes\.tst\OpenWithProgids|Test.Document", rows.Keys);
        Assert.Contains(@"Software\Classes\.tstx\OpenWithProgids|Test.Document", rows.Keys);
        Assert.DoesNotContain(@"Software\Classes\.tst|@", rows.Keys);
        Assert.DoesNotContain(rows.Keys, k => k.Contains("UserChoice", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("application/x-test", rows[@"Software\Classes\.tst|Content Type"].Value);

        // Capabilities and RegisteredApplications make it show up in Settings, Default apps.
        var caps = @"Software\Test Co\Test App\Capabilities";
        Assert.Equal("Test App", rows[caps + "|ApplicationName"].Value);
        Assert.Equal("Test.Document", rows[caps + @"\FileAssociations|.tst"].Value);
        Assert.Equal("testapp", rows[caps + @"\URLAssociations|testapp"].Value);
        Assert.Equal(caps, rows[@"Software\RegisteredApplications|Test App"].Value);
    }

    [Fact]
    public void SetAsDefaultWritesTheExtensionDefault()
    {
        var project = NewProject(p => p with
        {
            FileAssociations = [new FileAssociationSpec([".tst"], null, "Test", "Tool.exe", SetAsDefault: true)],
        });
        var (_, rows) = BuildRows(project);
        Assert.Equal("TestApp.tst", rows[@"Software\Classes\.tst|@"].Value);
        Assert.Contains(@"Software\Classes\TestApp.tst|@", rows.Keys);
    }

    [Fact]
    public void ProtocolRows()
    {
        var (_, rows) = BuildRows(Shell());
        Assert.Equal("URL:testapp Protocol", rows[@"Software\Classes\testapp|@"].Value);
        Assert.Contains(@"Software\Classes\testapp|URL Protocol", rows.Keys);
        Assert.Null(rows[@"Software\Classes\testapp|URL Protocol"].Value);
        Assert.EndsWith(@" ""%1""", rows[@"Software\Classes\testapp\shell\open\command|@"].Value);
    }

    [Fact]
    public void ContextMenuRows()
    {
        var (_, rows) = BuildRows(Shell());
        Assert.Equal("Open with Test", rows[@"Software\Classes\*\shell\OpenwithTest|@"].Value);
        Assert.Contains(@"Software\Classes\Directory\shell\OpenwithTest|Icon", rows.Keys);
        Assert.EndsWith(@" ""%1""", rows[@"Software\Classes\Directory\shell\OpenwithTest\command|@"].Value);
        Assert.EndsWith(@" ""%V""", rows[@"Software\Classes\Directory\Background\shell\OpenwithTest\command|@"].Value);
        Assert.Contains(@"Software\Classes\SystemFileAssociations\.txt\shell\OpenwithTest\command|@", rows.Keys);
    }

    [Fact]
    public void ContextMenuWithoutIconWritesNoIconValue()
    {
        var project = NewProject(p => p with
        {
            ContextMenu = [new ContextMenuSpec("Plain", null, "Tool.exe", On: [ContextMenuTarget.Folders])],
        });
        var (_, rows) = BuildRows(project);
        Assert.DoesNotContain(rows.Keys, k => k.EndsWith("|Icon", StringComparison.Ordinal));
    }

    [Fact]
    public void EachEntryIsOneComponentInTheProgramFeature()
    {
        var (msi, _) = BuildRows(Shell());
        var components = Query(msi, "SELECT `Component` FROM `Component`", 1).Select(r => r[0]!).Where(c => c.StartsWith("c_shell_", StringComparison.Ordinal)).ToList();
        Assert.Equal(4, components.Count); // association, protocol, context menu, capabilities
        Assert.All(components, c => Assert.Single(Query(msi, $"SELECT `Feature_` FROM `FeatureComponents` WHERE `Component_` = '{c}'", 1)));
    }

    [Fact]
    public void BuildIsDeterministic()
    {
        var a = Dump(BuildOk(Shell(), "a.msi").OutputPath!);
        var b = Dump(BuildOk(Shell(), "b.msi").OutputPath!);
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData(InstallScope.PerUser)]
    [InlineData(InstallScope.PerMachine)]
    [InlineData(InstallScope.Dual)]
    public void PackageHasNoIceErrors(InstallScope scope)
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

        var project = Shell(scope);
        if (scope == InstallScope.PerUser)
        {
            project = project with { InstallDir = @"[ProgramFiles]\Test App" };
        }

        var msi = BuildOk(project).OutputPath!;
        var ice = IceValidator.Validate(msi, cub);
        foreach (var d in ice)
        {
            output.WriteLine("ICE " + d);
        }

        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void ProgramThatIsNotInstalledIsAnError()
    {
        var result = Build(NewProject(p => p with { Protocols = [new ProtocolSpec("testapp", null, "missing.exe")] }));
        Assert.Contains(Errors(result), d => d.Code == ShellBuildCodes.ProgramNotInstalled);
    }

    [Fact]
    public void IconThatIsNotInstalledIsAnError()
    {
        var result = Build(NewProject(p => p with { Protocols = [new ProtocolSpec("testapp", null, "Tool.exe", Icon: "nope.ico")] }));
        Assert.Contains(Errors(result), d => d.Code == ShellBuildCodes.IconNotInstalled);
    }

    [Fact]
    public void DuplicateMenuIdOnTheSamePlaceIsAnError()
    {
        var entry = new ContextMenuSpec("Same", null, "Tool.exe", On: [ContextMenuTarget.Folders]);
        var result = Build(NewProject(p => p with { ContextMenu = [entry, entry with { Name = "Same!" }] }));
        Assert.Contains(Errors(result), d => d.Code == ShellBuildCodes.DuplicateShellRegistry);
    }

    [Fact]
    public void LongKeyIsAnError()
    {
        var result = Build(NewProject(p => p with
        {
            FileAssociations = [new FileAssociationSpec([".tst"], "A" + new string('b', 38), "x", "Tool.exe", Verbs: null)],
            ContextMenu = [new ContextMenuSpec("x", new string('v', 64), "Tool.exe", Extensions: [".a" + new string('c', 200)])],
        }));
        Assert.Contains(Errors(result), d => d.Code == ShellBuildCodes.InvalidShellValue);
    }
}
