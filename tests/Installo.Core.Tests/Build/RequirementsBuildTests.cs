using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Rows planned for the <c>requirements</c> section.</summary>
public sealed class RequirementsBuildTests : BuildTestBase
{
    private InstalloProject With(RequirementsSpec requirements) => NewProject(p => p with { Requirements = requirements });

    private static WindowsRequirement Win(string text)
    {
        Assert.True(WindowsRequirement.TryParse(text, out var result));
        return result!;
    }

    private static List<string?[]> Launch(string msi) => Query(msi, "SELECT `Condition`, `Description` FROM `LaunchCondition`", 2);

    private static string?[] LaunchContaining(string msi, string text) => Assert.Single(Launch(msi), r => r[0]!.Contains(text, StringComparison.Ordinal));

    [Fact]
    public void NoRequirementsAddsNothing()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.DoesNotContain(Launch(msi), r => r[0]!.Contains("VersionNT", StringComparison.Ordinal));
        Assert.DoesNotContain(Query(msi, "SELECT `Property` FROM `Property`", 1), r => r[0]!.StartsWith("INSTALLO_REQ", StringComparison.Ordinal));
        Assert.False(MsiHasTable(msi, "RegLocator"));
    }

    [Fact]
    public void WindowsBuildNumber()
    {
        var msi = BuildOk(With(new RequirementsSpec { Windows = Win("10.0.17763") })).OutputPath!;
        var row = LaunchContaining(msi, "VersionNT");
        Assert.Equal("Installed OR (VersionNT >= 1000 AND WindowsBuild >= 17763)", row[0]);
        Assert.Equal("[ProductName] requires Windows version 10.0.17763 or later.", row[1]);
    }

    [Theory]
    [InlineData("6.1", "Installed OR (VersionNT >= 601)")]
    [InlineData("10", "Installed OR (VersionNT >= 1000)")]
    [InlineData("11", "Installed OR (VersionNT >= 1000 AND WindowsBuild >= 22000)")]
    [InlineData("server2019", "Installed OR (VersionNT >= 1000 AND WindowsBuild >= 17763)")]
    public void WindowsAliases(string text, string condition)
    {
        var msi = BuildOk(With(new RequirementsSpec { Windows = Win(text) })).OutputPath!;
        Assert.Equal(condition, LaunchContaining(msi, "VersionNT")[0]);
    }

    [Fact]
    public void WindowsAliasMessageUsesTheFriendlyName()
    {
        var msi = BuildOk(With(new RequirementsSpec { Windows = Win("server2022") })).OutputPath!;
        Assert.Equal("[ProductName] requires Windows Server 2022 or later.", LaunchContaining(msi, "VersionNT")[1]);
    }

    [Fact]
    public void ArchitectureAdminAndMemory()
    {
        var msi = BuildOk(With(new RequirementsSpec { Architecture = Platform.Arm64, Admin = true, MemoryMb = 2048 })).OutputPath!;
        Assert.Equal("Installed OR (%PROCESSOR_ARCHITECTURE=\"ARM64\" OR %PROCESSOR_ARCHITEW6432=\"ARM64\")", LaunchContaining(msi, "ARM64")[0]);
        Assert.Equal("Installed OR (Privileged)", LaunchContaining(msi, "Privileged")[0]);
        var memory = LaunchContaining(msi, "PhysicalMemory");
        Assert.Equal("Installed OR (PhysicalMemory >= 2048)", memory[0]);
        Assert.Equal("[ProductName] requires at least 2048 MB of memory (RAM).", memory[1]);
    }

    [Fact]
    public void X64ArchitectureUsesVersionNT64()
    {
        var msi = BuildOk(With(new RequirementsSpec { Architecture = Platform.X64 })).OutputPath!;
        Assert.Equal("Installed OR (VersionNT64)", LaunchContaining(msi, "VersionNT64")[0]);
    }

    [Fact]
    public void X86PackageMayRequire64BitWindowsButAn64BitPackageCannotRequireX86()
    {
        var msi = BuildOk(NewProject(p => p with { Platform = Platform.X86, Requirements = new RequirementsSpec { Architecture = Platform.X64 } })).OutputPath!;
        Assert.Contains(Launch(msi), r => r[0] == "Installed OR (VersionNT64)");

        var result = Build(With(new RequirementsSpec { Architecture = Platform.X86 }));
        Assert.Contains(Errors(result), d => d.Code == RequirementCodes.ArchitectureConflict);

        result = Build(NewProject(p => p with { Platform = Platform.Arm64, Requirements = new RequirementsSpec { Architecture = Platform.X64 } }));
        Assert.Contains(Errors(result), d => d.Code == RequirementCodes.ArchitectureConflict);
    }

    [Fact]
    public void RegistryRequirementWithMinVersion()
    {
        var msi = BuildOk(With(new RequirementsSpec
        {
            Installed = [new InstalledRequirement("Contoso Runtime", RequirementSource.Registry, @"HKLM\Software\Contoso\Runtime@Version", "2.0")],
        })).OutputPath!;

        Assert.Equal("InstalloReq1|2|Software\\Contoso\\Runtime|Version|18", Rowsets(msi, "RegLocator", "`Signature_`,`Root`,`Key`,`Name`,`Type`"));
        Assert.Equal("INSTALLO_REQ1|InstalloReq1", Rowsets(msi, "AppSearch", "`Property`,`Signature_`"));
        Assert.True(MsiHasTable(msi, "Signature"));
        var row = LaunchContaining(msi, "INSTALLO_REQ1");
        Assert.Equal("Installed OR (INSTALLO_REQ1 >= \"2.0\")", row[0]);
        Assert.Equal("[ProductName] requires Contoso Runtime version 2.0 or later. Install or update it, then run this installer again.", row[1]);
        Assert.Contains("INSTALLO_REQ1", Properties(msi)["SecureCustomProperties"].Split(';'));

        // AppSearch runs before LaunchConditions in both sequences.
        foreach (var table in new[] { "InstallExecuteSequence", "InstallUISequence" })
        {
            var sequence = Query(msi, $"SELECT `Action`, `Sequence` FROM `{table}`", 2).ToDictionary(r => r[0]!, r => int.Parse(r[1]!));
            Assert.True(sequence["AppSearch"] < sequence["LaunchConditions"], table);
        }
    }

    [Fact]
    public void RegistryKeyOnlyAndAbsentRequirement()
    {
        var msi = BuildOk(With(new RequirementsSpec
        {
            Installed =
            [
                new InstalledRequirement("Legacy", RequirementSource.Registry, @"HKCU\Software\Legacy", Present: false),
                new InstalledRequirement("Legacy 2", RequirementSource.Registry, @"HKLM\Software\Legacy2@Version", "3.0", Present: false),
            ],
        })).OutputPath!;
        Assert.Equal("InstalloReq1|1|Software\\Legacy|~|18\nInstalloReq2|2|Software\\Legacy2|Version|18", Rowsets(msi, "RegLocator", "`Signature_`,`Root`,`Key`,`Name`,`Type`"));
        var first = LaunchContaining(msi, "INSTALLO_REQ1");
        Assert.Equal("Installed OR (NOT INSTALLO_REQ1)", first[0]);
        Assert.Equal("[ProductName] cannot be installed while Legacy is installed. Uninstall Legacy, then run this installer again.", first[1]);
        Assert.Equal("Installed OR (NOT INSTALLO_REQ2 OR INSTALLO_REQ2 < \"3.0\")", LaunchContaining(msi, "INSTALLO_REQ2")[0]);
    }

    [Fact]
    public void X86PackageSearchesTheNativeRegistryView()
    {
        var msi = BuildOk(NewProject(p => p with
        {
            Platform = Platform.X86,
            Requirements = new RequirementsSpec { Installed = [new InstalledRequirement("A", RequirementSource.Registry, @"HKLM\Software\A@V")] },
        })).OutputPath!;
        Assert.Equal("2", Assert.Single(Query(msi, "SELECT `Type` FROM `RegLocator`", 1))[0]);
    }

    [Fact]
    public void FileRequirementUsesSignatureAndDrLocator()
    {
        var msi = BuildOk(With(new RequirementsSpec
        {
            Installed = [new InstalledRequirement("Agent", RequirementSource.File, @"[ProgramFilesFolder]Contoso Agent\agent-tool.exe", "4.1.0.0", "Agent too old.")],
        })).OutputPath!;
        Assert.Equal("InstalloReq1|AGENTT~1.EXE|agent-tool.exe|4.1.0.0", Rowsets(msi, "Signature", "`Signature`,`FileName`,`MinVersion`"));
        Assert.Equal("InstalloReq1|~|[ProgramFilesFolder]Contoso Agent|~", Rowsets(msi, "DrLocator", "`Signature_`,`Parent`,`Path`,`Depth`"));
        Assert.Equal("INSTALLO_REQ1|InstalloReq1", Rowsets(msi, "AppSearch", "`Property`,`Signature_`"));
        var row = LaunchContaining(msi, "INSTALLO_REQ1");
        Assert.Equal("Installed OR (INSTALLO_REQ1)", row[0]);
        Assert.Equal("Agent too old.", row[1]);
    }

    [Fact]
    public void ProductRequirementUsesAnUpgradeRow()
    {
        var guid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var msi = BuildOk(With(new RequirementsSpec
        {
            Installed = [new InstalledRequirement("Other", RequirementSource.Product, guid.ToString("B").ToUpperInvariant(), "2.0.0")],
        })).OutputPath!;
        Assert.Contains("{11111111-2222-3333-4444-555555555555}|2.0.0|~|~|258|~|INSTALLO_REQ1", Rowsets(msi, "Upgrade", "`UpgradeCode`,`VersionMin`,`VersionMax`,`Language`,`Attributes`,`Remove`,`ActionProperty`").Split('\n'));
        Assert.Equal("Installed OR (INSTALLO_REQ1)", LaunchContaining(msi, "INSTALLO_REQ1")[0]);
        Assert.False(MsiHasTable(msi, "AppSearch")); // a product is found by FindRelatedProducts, not by a search
    }

    [Fact]
    public void ProductRequirementWithAFixedProductCodeStillSchedulesFindRelatedProducts()
    {
        var guid = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var msi = BuildOk(NewProject(p => p with
        {
            Product = p.Product with { ProductCode = Guid.Parse("99999999-2222-3333-4444-555555555555") },
            Requirements = new RequirementsSpec { Installed = [new InstalledRequirement("Other", RequirementSource.Product, guid.ToString("B").ToUpperInvariant())] },
        })).OutputPath!;
        Assert.Contains(Query(msi, "SELECT `Action` FROM `InstallExecuteSequence`", 1), r => r[0] == "FindRelatedProducts");
    }

    [Fact]
    public void CustomRequirementKeepsItsMessage()
    {
        var msi = BuildOk(With(new RequirementsSpec { Custom = [new CustomRequirement("VersionNT64 AND NOT MsiNTProductType=1", "Servers only.")] })).OutputPath!;
        var row = LaunchContaining(msi, "MsiNTProductType");
        Assert.Equal("Installed OR (VersionNT64 AND NOT MsiNTProductType=1)", row[0]);
        Assert.Equal("Servers only.", row[1]);
    }

    [Fact]
    public void CustomRequirementWithoutMessageGetsAGenericOne()
    {
        var msi = BuildOk(With(new RequirementsSpec { Custom = [new CustomRequirement("VersionNT64")] })).OutputPath!;
        Assert.Equal("This computer does not meet a requirement of [ProductName].", LaunchContaining(msi, "VersionNT64")[1]);
    }

    [Fact]
    public void HebrewProductGetsHebrewMessages()
    {
        var msi = BuildOk(NewProject(p => p with
        {
            Product = p.Product with { Language = 1037 },
            Requirements = new RequirementsSpec { Windows = Win("11"), Admin = true, MemoryMb = 4096 },
        })).OutputPath!;
        Assert.Equal("[ProductName] דורש Windows 11 ואילך.", LaunchContaining(msi, "VersionNT")[1]);
        Assert.Contains("מנהל", LaunchContaining(msi, "Privileged")[1], StringComparison.Ordinal);
        Assert.Equal("[ProductName] דורש לפחות 4096 MB של זיכרון (RAM).", LaunchContaining(msi, "PhysicalMemory")[1]);
    }

    [Fact]
    public void DuplicateConditionsAndTooLongTextAreErrors()
    {
        var duplicate = Build(With(new RequirementsSpec { Admin = true, Custom = [new CustomRequirement("Privileged")] }));
        Assert.Contains(Errors(duplicate), d => d.Code == RequirementCodes.Duplicate);

        var longCondition = Build(With(new RequirementsSpec { Custom = [new CustomRequirement("A=" + new string('1', 260))] }));
        Assert.Contains(Errors(longCondition), d => d.Code == RequirementCodes.TooLong);

        var longMessage = Build(With(new RequirementsSpec { Custom = [new CustomRequirement("VersionNT64", new string('x', 256))] }));
        Assert.Contains(Errors(longMessage), d => d.Code == RequirementCodes.TooLong);
    }

    [Fact]
    public void BuildIsDeterministic()
    {
        var requirements = new RequirementsSpec
        {
            Windows = Win("server2019"),
            Admin = true,
            Installed = [new InstalledRequirement("A", RequirementSource.Registry, @"HKLM\Software\A@V", "1.0")],
        };
        string Rows(string name) { var msi = BuildOk(With(requirements), name).OutputPath!; return Rowsets(msi, "LaunchCondition", "`Condition`,`Description`") + Rowsets(msi, "RegLocator", "`Signature_`,`Key`") + Rowsets(msi, "AppSearch", "`Property`,`Signature_`"); }
        Assert.Equal(Rows("one.msi"), Rows("two.msi"));
    }

    [Fact]
    public void RequirementsPackageHasNoIceErrors()
    {
        string cub;
        try
        {
            cub = Installo.Core.Validation.IceCubLocator.Locate();
        }
        catch (FileNotFoundException)
        {
            return; // darice.cub (Windows SDK) not found: skipped
        }

        var project = With(new RequirementsSpec
        {
            Windows = Win("10.0.17763"),
            Architecture = Platform.X64,
            Admin = true,
            MemoryMb = 1024,
            Installed =
            [
                new InstalledRequirement("Runtime", RequirementSource.Registry, @"HKLM\Software\Contoso\Runtime@Version", "2.0"),
                new InstalledRequirement("Agent", RequirementSource.File, @"[ProgramFilesFolder]Contoso\agent.exe", "1.0"),
                new InstalledRequirement("Other", RequirementSource.Product, "{11111111-2222-3333-4444-555555555555}", Present: false),
            ],
            Custom = [new CustomRequirement("VersionNT64 AND NOT MsiNTProductType=1")],
        });
        var result = BuildOk(project);
        var ice = Installo.Core.Validation.IceValidator.Validate(result.OutputPath!, cub);
        Assert.DoesNotContain(ice, d => d.Severity == Severity.Error);
    }
}
