using Installo.Core.Diagnostics;
using Installo.Core.Import;
using Installo.Core.Import.Vdproj;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Import;

/// <summary>Imports small hand-written Visual Studio setup projects and checks the YAML and the report.</summary>
public sealed class VdprojImporterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-vdproj-import-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private const string Project = """
        "DeployProject"
        {
        "VSVersion" = "3:800"
        "ProjectName" = "8:Notes Setup"
        "Hierarchy"
        {
        }
        "Deployable"
        {
            "CustomAction"
            {
                "{AAAAAAAA-0000-0000-0000-000000000001}:_CA1"
                {
                "Name" = "8:Primary output from Notes (Active)"
                "Arguments" = "8:/quiet"
                "InstallAction" = "3:1"
                "InstallerClass" = "11:TRUE"
                }
            }
            "ExternalPersistence"
            {
                "LaunchCondition"
                {
                    "{BBBBBBBB-0000-0000-0000-000000000001}:_LC1"
                    {
                    "Name" = "8:.NET Framework"
                    "FrameworkVersion" = "8:.NETFramework,Version=v4.7.2"
                    }
                }
            }
            "File"
            {
                "{1FB2D0AE-D3B9-43E4-B9B4-AA5D1BFD5E86}:_F1"
                {
                "SourcePath" = "8:..\\bin\\Release\\Notes.exe"
                "TargetName" = "8:Notes.exe"
                "Folder" = "8:_APP"
                "Exclude" = "11:FALSE"
                }
                "{1FB2D0AE-D3B9-43E4-B9B4-AA5D1BFD5E86}:_F2"
                {
                "SourcePath" = "8:..\\bin\\Release\\plugin.dll"
                "TargetName" = "8:plugin.dll"
                "Folder" = "8:_SUB"
                }
                "{1FB2D0AE-D3B9-43E4-B9B4-AA5D1BFD5E86}:_F3"
                {
                "SourcePath" = "8:..\\bin\\Release\\font.ttf"
                "TargetName" = "8:font.ttf"
                "Folder" = "8:_FONTS"
                }
            }
            "Folder"
            {
                "{3C67513D-01DD-4637-8A68-80971EB9504F}:_APP"
                {
                "DefaultLocation" = "8:[ProgramFilesFolder][Manufacturer]\\[ProductName]"
                "Name" = "8:#1925"
                "Property" = "8:TARGETDIR"
                    "Folders"
                    {
                        "{11111111-2222-3333-4444-555555555555}:_SUB"
                        {
                        "Name" = "8:plugins"
                        "Folders"
                        {
                        }
                        }
                    }
                }
                "{1525181F-901A-416C-8A58-119130FE478E}:_MENU"
                {
                "Name" = "8:#1919"
                "Folders"
                {
                }
                }
                "{9EF0B969-E518-4E46-987F-47570745A589}:_DESK"
                {
                "Name" = "8:#1916"
                "Folders"
                {
                }
                }
                "{99999999-2222-3333-4444-555555555555}:_FONTS"
                {
                "Name" = "8:Fonts Folder"
                "Folders"
                {
                }
                }
            }
            "Registry"
            {
                "HKLM"
                {
                    "Keys"
                    {
                        "{CCCCCCCC-0000-0000-0000-000000000001}:_K1"
                        {
                        "Name" = "8:Software"
                        "Keys"
                        {
                            "{CCCCCCCC-0000-0000-0000-000000000002}:_K2"
                            {
                            "Name" = "8:[Manufacturer]"
                            "Values"
                            {
                                "{DDDDDDDD-0000-0000-0000-000000000001}:_V1"
                                {
                                "Name" = "8:Home"
                                "Value" = "8:[TARGETDIR]"
                                "ValueTypes" = "3:1"
                                }
                                "{DDDDDDDD-0000-0000-0000-000000000002}:_V2"
                                {
                                "Name" = "8:Level"
                                "Value" = "3:7"
                                "ValueTypes" = "3:3"
                                }
                            }
                            }
                        }
                        }
                    }
                }
            }
            "Shortcut"
            {
                "{970C0BB2-C7D0-45D7-ABFA-7EC378858BC0}:_S1"
                {
                "Name" = "8:Notes"
                "Arguments" = "8:"
                "Target" = "8:_F1"
                "Folder" = "8:_MENU"
                }
                "{970C0BB2-C7D0-45D7-ABFA-7EC378858BC0}:_S2"
                {
                "Name" = "8:Notes Desktop"
                "Target" = "8:_F1"
                "Folder" = "8:_DESK"
                }
                "{970C0BB2-C7D0-45D7-ABFA-7EC378858BC0}:_S3"
                {
                "Name" = "8:Broken"
                "Target" = "8:_F3"
                "Folder" = "8:_DESK"
                }
            }
            "ProjectOutput"
            {
                "{8062640A-9F5D-4B66-B0C4-2D4C4A2B7C8E}:_PO1"
                {
                "SourcePath" = "8:..\\obj\\Release\\Contoso.Core.dll"
                "Folder" = "8:_APP"
                "OutputGroupCanonicalName" = "8:Built"
                }
                "{8062640A-9F5D-4B66-B0C4-2D4C4A2B7C8E}:_PO2"
                {
                "SourcePath" = "8:"
                "Folder" = "8:_APP"
                "OutputGroupCanonicalName" = "8:Symbols"
                }
            }
            "BootstrapperPackage"
            {
                "{EDC2488A-8267-493A-A98E-7D9C3B36CDF3}:Microsoft.NetCore.DesktopRuntime.8.0.x64"
                {
                "Name" = "8:.NET Desktop Runtime 8.0 (x64)"
                "ProductCode" = "8:Microsoft.NetCore.DesktopRuntime.8.0.x64"
                }
                "{EDC2488A-8267-493A-A98E-7D9C3B36CDF3}:Microsoft.Net.Framework.4.8"
                {
                "Name" = "8:.NET Framework 4.8"
                "ProductCode" = "8:Microsoft.Net.Framework.4.8"
                }
            }
        }
        "Product"
        {
        "Name" = "8:Microsoft Visual Studio"
        "ProductName" = "8:Contoso Notes"
        "ProductCode" = "8:{0A0A0A0A-1111-2222-3333-444444444444}"
        "UpgradeCode" = "8:{6A1F0C52-7B38-4D5E-9E41-3C2B8D7A9F10}"
        "RemovePreviousVersions" = "11:TRUE"
        "DetectNewerInstalledVersion" = "11:TRUE"
        "InstallAllUsers" = "11:TRUE"
        "ProductVersion" = "8:3.1.0"
        "Manufacturer" = "8:Contoso Ltd"
        "ARPHELPLINK" = "8:https://contoso.example/help"
        "TargetPlatform" = "3:1"
        }
        }
        """;

    private ImportResult Import(string text)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "Setup.vdproj");
        File.WriteAllText(path, text);
        var result = VdprojImporter.Import(path, new VdprojImportOptions(_dir));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var parsed = ProjectParser.Parse(result.Yaml, Path.Combine(_dir, "installo.yaml"));
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        return result;
    }

    [Fact]
    public void MapsIdentityFoldersFilesShortcutsAndRegistry()
    {
        var r = Import(Project);
        Assert.Contains("upgradeCode: 6A1F0C52-7B38-4D5E-9E41-3C2B8D7A9F10", r.Yaml);
        Assert.DoesNotContain("0A0A0A0A", r.Yaml);
        Assert.Contains("name: Contoso Notes", r.Yaml);
        Assert.Contains("version: 3.1.0", r.Yaml);
        Assert.Contains("helpUrl: https://contoso.example/help", r.Yaml);
        Assert.Contains("platform: x64", r.Yaml);
        Assert.Contains("scope: perMachine", r.Yaml);
        Assert.Contains("installDir: \"[ProgramFiles]\\\\[Manufacturer]\\\\[ProductName]\"", r.Yaml);
        Assert.Contains("source: ../bin/Release/Notes.exe", r.Yaml);
        Assert.Contains("target: plugins", r.Yaml);
        Assert.Contains("location: startMenu", r.Yaml);
        Assert.Contains("location: desktop", r.Yaml);
        Assert.Contains("target: Notes.exe", r.Yaml);
        Assert.Contains("key: Software\\[Manufacturer]", r.Yaml);
        Assert.Contains("value: \"[INSTALLDIR]\"", r.Yaml);
        Assert.Contains("type: dword", r.Yaml);
        Assert.Contains("!! The UpgradeCode 6A1F0C52", r.Yaml);
        Assert.Contains("source: publish/", r.Yaml);
        Assert.Contains("dotnet-desktop-8", r.Yaml);
    }

    [Fact]
    public void ReportCoversCustomActionsOutputsAndPrerequisites()
    {
        var r = Import(Project);
        Assert.Contains("## Could not be mapped", r.Report);
        Assert.Contains("## Approximated", r.Report);
        Assert.Contains("## Mapped cleanly", r.Report);
        Assert.Matches(@"Setup\.vdproj:\d+", r.Report);
        Assert.Contains("Custom action 'Primary output from Notes (Active)'", r.Report);
        Assert.Contains("installer class", r.Report);
        Assert.Contains(".NET Framework", r.Report);
        Assert.Contains("Primary output", r.Report);
        Assert.Contains("publish", r.Report);
        Assert.Contains("'Symbols' output group", r.Report);
        Assert.Contains("font.ttf", r.Report);
        Assert.Contains("Shortcut 'Broken'", r.Report);
        Assert.Contains("ProductCode is not carried over", r.Report);
        Assert.Contains("Microsoft.Net.Framework.4.8", r.Report.Replace(".NET Framework 4.8", "Microsoft.Net.Framework.4.8"));
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.UpgradeCodeKept);
    }

    [Fact]
    public void GeneratesUpgradeCodeWhenMissing()
    {
        var r = Import("\"DeployProject\"\n{\n\"Deployable\"\n{\n}\n\"Product\"\n{\n\"ProductName\" = \"8:Tiny\"\n\"Manufacturer\" = \"8:Acme\"\n\"ProductVersion\" = \"8:1.0.0\"\n}\n}\n");
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.GeneratedValue && d.Message.Contains("UpgradeCode"));
        Assert.Contains("GENERATED", r.Yaml);
        Assert.Contains("publish/", r.Yaml);
    }

    [Fact]
    public void RejectsMalformedAndMissingInput()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "bad.vdproj");
        File.WriteAllText(path, "\"DeployProject\"\n{\n\"Product\"\n{\n");
        var r = VdprojImporter.Import(path);
        Assert.False(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.SourceMalformed);
        Assert.False(VdprojImporter.Import(Path.Combine(_dir, "none.vdproj")).Success);
    }
}
