using Installo.Core.Diagnostics;
using Installo.Core.Import;
using Installo.Core.Import.Inno;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Import;

/// <summary>Imports small hand-written Inno Setup scripts and checks the YAML and the report.</summary>
public sealed class InnoImporterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-inno-import-" + Guid.NewGuid().ToString("N"));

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

    private const string Script = """
        ; A small script written for the tests.
        #define MyAppName "Contoso Notes"
        #define MyAppExe "Notes.exe"
        #define Unknown Foo(1)

        [Setup]
        AppId={{6A1F0C52-7B38-4D5E-9E41-3C2B8D7A9F10}
        AppName={#MyAppName}
        AppVersion=2.4.1
        AppPublisher=Contoso Ltd
        AppSupportURL=https://contoso.example/support
        DefaultDirName={autopf}\{#MyAppName}
        PrivilegesRequired=admin
        ArchitecturesInstallIn64BitMode=x64compatible
        OutputBaseFilename=setup

        [Tasks]
        Name: "desktopicon"; Description: "Create a desktop icon"; GroupDescription: "Icons"; Flags: unchecked

        [Components]
        Name: "main"; Description: "Main files"; Types: full; Flags: fixed
        Name: "help"; Description: "Help files"; Types: full

        [Files]
        Source: "dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: main
        Source: "docs\*.pdf"; DestDir: "{app}\docs"; Components: help; Excludes: "draft*.pdf"
        Source: "tools\helper.dll"; DestDir: "{sys}"
        Source: "ext\x.dll"; DestDir: "{app}"; DestName: "y.dll"
        Source: "{#Missing}\a.txt"; DestDir: "{app}"

        [Icons]
        Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
        Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon
        Name: "{group}\Uninstall"; Filename: "{uninstallexe}"

        [Registry]
        Root: HKCU; Subkey: "Software\Contoso\Notes"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}"; Flags: uninsdeletekey
        Root: HKLM; Subkey: "Software\Contoso\Notes"; ValueType: dword; ValueName: "Level"; ValueData: "$10"

        [Run]
        Filename: "{app}\{#MyAppExe}"; Description: "Launch"; Flags: nowait postinstall skipifsilent
        Filename: "{app}\tools\setup.cmd"; Parameters: "/q"; Flags: runhidden
        Filename: "{sys}\cmd.exe"; Parameters: "/c echo"

        [UninstallDelete]
        Type: filesandordirs; Name: "{app}\logs"

        [Code]
        function InitializeSetup(): Boolean;
        begin
          Result := True;
        end;
        """;

    private ImportResult Import(string text, Dictionary<string, string>? defines = null)
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "app.iss");
        File.WriteAllText(path, text);
        var result = InnoImporter.Import(path, new InnoImportOptions(_dir, defines));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var parsed = ProjectParser.Parse(result.Yaml, Path.Combine(_dir, "installo.yaml"));
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        return result;
    }

    [Fact]
    public void MapsIdentityDirectoryPlatformAndFiles()
    {
        var r = Import(Script);
        Assert.Contains("upgradeCode: 6A1F0C52-7B38-4D5E-9E41-3C2B8D7A9F10", r.Yaml);
        Assert.Contains("name: Contoso Notes", r.Yaml);
        Assert.Contains("manufacturer: Contoso Ltd", r.Yaml);
        Assert.Contains("version: 2.4.1", r.Yaml);
        Assert.Contains("supportUrl: https://contoso.example/support", r.Yaml);
        Assert.Contains("platform: x64", r.Yaml);
        Assert.Contains("scope: perMachine", r.Yaml);
        Assert.Contains("installDir: \"[ProgramFiles]\\\\[ProductName]\"", r.Yaml);
        Assert.Contains("source: dist/", r.Yaml);
        Assert.Contains("source: docs/*.pdf", r.Yaml);
        Assert.Contains("target: docs", r.Yaml);
        Assert.Contains("!! UpgradeCode 6A1F0C52", r.Yaml);
    }

    [Fact]
    public void MapsShortcutsRegistryFeaturesAndLaunch()
    {
        var r = Import(Script);
        Assert.Contains("location: startMenu", r.Yaml);
        Assert.Contains("location: desktop", r.Yaml);
        Assert.DoesNotContain("Uninstall", r.Yaml.Replace("uninstall", ""));
        Assert.Contains("root: HKCU", r.Yaml);
        Assert.Contains("value: \"[INSTALLDIR]\"", r.Yaml);
        Assert.Contains("type: dword", r.Yaml);
        Assert.Contains("value: \"16\"", r.Yaml);
        Assert.Contains("id: main", r.Yaml);
        Assert.Contains("required: true", r.Yaml);
        Assert.Contains("id: desktopicon", r.Yaml);
        Assert.Contains("feature: main", r.Yaml);
        Assert.Contains("launchAfterInstall: Notes.exe", r.Yaml);
        Assert.Contains("run: tools\\setup.cmd", r.Yaml);
    }

    [Fact]
    public void ReportListsWhatCouldNotBeMapped()
    {
        var r = Import(Script);
        Assert.Contains("## Could not be mapped", r.Report);
        Assert.Contains("## Approximated", r.Report);
        Assert.Contains("## Mapped cleanly", r.Report);
        Assert.Matches(@"app\.iss:\d+", r.Report);
        Assert.Contains("[Code]", r.Report);
        Assert.Contains("InitializeSetup", r.Report);
        Assert.Contains("outside {app}", r.Report);
        Assert.Contains("[UninstallDelete]", r.Report);
        Assert.Contains("DestName", r.Report);
        Assert.Contains("{sys}\\cmd.exe", r.Report);
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.UpgradeCodeFromAppId);
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.UnresolvedVariable && d.Message.Contains("Missing"));
    }

    [Fact]
    public void GeneratesUpgradeCodeLoudlyWhenAppIdIsNotAGuid()
    {
        var r = Import("[Setup]\nAppName=Tool\nAppVersion=1.0\nAppPublisher=Acme\nAppId=my-tool\nDefaultDirName={localappdata}\\Tool\nPrivilegesRequired=lowest\n[Files]\nSource: \"tool.exe\"; DestDir: \"{app}\"\n");
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.GeneratedValue && d.Message.Contains("UpgradeCode"));
        Assert.Contains("GENERATED", r.Yaml);
        Assert.Contains("scope: perUser", r.Yaml);
        Assert.Contains("platform: x86", r.Yaml);
        Assert.Contains("installDir: \"[LocalAppDataFolder]\\\\[ProductName]\"", r.Yaml);
        Assert.Contains("version: 1.0.0", r.Yaml);
        var again = Import("[Setup]\nAppName=Tool\nAppVersion=1.0\nAppPublisher=Acme\nAppId=my-tool\n[Files]\nSource: \"tool.exe\"; DestDir: \"{app}\"\n");
        Assert.Equal(r.Project!.Product.UpgradeCode, again.Project!.Product.UpgradeCode);
    }

    [Fact]
    public void PreprocessorHandlesDefinesIfdefAndReportsTheRest()
    {
        var r = Import("#define Name \"Pre\"\n#ifdef Name\n[Setup]\nAppName={#Name}\n#else\n[Setup]\nAppName=Wrong\n#endif\nAppVersion=1.0.0\nAppPublisher=P\n#include \"other.iss\"\n[Files]\nSource: \"a.exe\"; DestDir: \"{app}\"\n");
        Assert.Contains("name: Pre", r.Yaml);
        Assert.DoesNotContain("Wrong", r.Yaml);
        Assert.Contains("#include", r.Report);
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.PreprocessorApproximated);
    }

    [Fact]
    public void RejectsFilesThatAreNotScripts()
    {
        var path = Path.Combine(_dir, "bad.iss");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, "hello world\n");
        var r = InnoImporter.Import(path);
        Assert.False(r.Success);
        Assert.Contains(r.Diagnostics, d => d.Code == ImportCodes.SourceMalformed);
        Assert.False(InnoImporter.Import(Path.Combine(_dir, "none.iss")).Success);
    }
}
