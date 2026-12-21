using System.Diagnostics;
using System.Text;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Build.EmbeddedUi;

/// <summary>
/// The install folder is always shown as a full path ("C:\Program Files\..."), never as the template "[ProgramFiles64Folder]Name": the data
/// the editor preview hands to the native preview, and the native preview itself (a template and its resolved path draw the same picture).
/// </summary>
public sealed class FolderPathPreviewTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-folder-preview-" + Guid.NewGuid().ToString("N"));

    public FolderPathPreviewTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static string Folder(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    private EmbeddedUiPreviewData Data(string installDir)
    {
        var yaml = $"""
            product:
              name: 3-Axis Mill Controller
              manufacturer: Contoso
              version: 1.0.0
              upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
              language: he
            platform: {(installDir.StartsWith("[ProgramFilesFolder]", StringComparison.Ordinal) || installDir.StartsWith("[CommonFilesFolder]", StringComparison.Ordinal) ? "x86" : "x64")}
            installDir: '{installDir}'
            files:
              - source: app
            """;
        var result = ProjectParser.Parse(yaml.ReplaceLineEndings("\n"), Path.Combine(_dir, "installo.yaml"));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        return EmbeddedUiPreviewData.Create(result.Project!);
    }

    [Theory]
    [InlineData("[ProgramFiles64Folder]Contoso\\3-Axis Mill Controller\\")]
    [InlineData("[ProgramFiles64Folder]\\Contoso\\3-Axis Mill Controller\\")]
    [InlineData("[ProgramFiles64Folder]Contoso\\3-Axis Mill Controller")]
    public void FolderOfTheProjectIsTheFullPathWhetherOrNotABackslashFollowsTheBracket(string template)
    {
        var data = Data(template);

        Assert.Equal(Path.Combine(Folder(Environment.SpecialFolder.ProgramFiles), "Contoso", "3-Axis Mill Controller") + "\\", data.InstallDir);
        Assert.DoesNotContain('[', data.InstallDir);
    }

    [Theory]
    [InlineData("ProgramFilesFolder", Environment.SpecialFolder.ProgramFilesX86)]
    [InlineData("ProgramFiles64Folder", Environment.SpecialFolder.ProgramFiles)]
    [InlineData("CommonFilesFolder", Environment.SpecialFolder.CommonProgramFilesX86)]
    [InlineData("CommonFiles64Folder", Environment.SpecialFolder.CommonProgramFiles)]
    [InlineData("LocalAppDataFolder", Environment.SpecialFolder.LocalApplicationData)]
    [InlineData("AppDataFolder", Environment.SpecialFolder.ApplicationData)]
    [InlineData("CommonAppDataFolder", Environment.SpecialFolder.CommonApplicationData)]
    public void EveryStandardFolderRootResolves(string root, Environment.SpecialFolder expected)
    {
        var data = Data($"[{root}]Acme\\3-Axis\\");

        Assert.Equal(Path.Combine(Folder(expected), "Acme", "3-Axis") + "\\", data.InstallDir);
    }

    private static FileInfo? PreviewDll()
    {
        var dll = EmbeddedUiLocator.FindDll("x64", preview: true);
        return dll is not null && Encoding.Latin1.GetString(File.ReadAllBytes(dll.FullName)).Contains("PreviewEmbeddedUIW", StringComparison.Ordinal) ? dll : null;
    }

    private string Render(FileInfo dll, string name, string page, string language, string product, string folder)
    {
        var config = Path.Combine(_dir, name + ".cfg");
        File.WriteAllLines(config, ["product=" + product, "version=1.0.0", "vendor=Contoso", "dir=" + folder], new UTF8Encoding(false));
        var png = Path.Combine(_dir, name + ".png");
        var rundll = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "rundll32.exe");
        using var process = Process.Start(new ProcessStartInfo(rundll, $"\"{dll.FullName}\",PreviewEmbeddedUI page={page} lang={language} dark=0 scale=1 config={config} shot={png}") { UseShellExecute = false })!;
        if (!process.WaitForExit(60_000))
        {
            process.Kill(true);
            throw new TimeoutException("The native preview did not finish.");
        }

        return png;
    }

    [Theory]
    [InlineData("folder", "en")]
    [InlineData("ready", "en")]
    [InlineData("folder", "he")]
    [InlineData("ready", "he")]
    public void NativePreviewDrawsATemplateFolderLikeItsResolvedPath(string page, string language)
    {
        // Needs the preview DLL from build-native.ps1 and a desktop session; without them there is nothing to draw.
        if (PreviewDll() is not { } dll)
        {
            return;
        }

        var resolved = Path.Combine(Folder(Environment.SpecialFolder.ProgramFiles), "Contoso", "3-Axis Mill Controller") + "\\";
        var fromTemplate = Render(dll, "t-" + page + language, page, language, "3-Axis Mill Controller", "[ProgramFiles64Folder]Contoso\\3-Axis Mill Controller\\");
        var fromPath = Render(dll, "p-" + page + language, page, language, "3-Axis Mill Controller", resolved);
        var other = Render(dll, "o-" + page + language, page, language, "3-Axis Mill Controller", "C:\\Somewhere\\Else\\");

        Assert.True(File.Exists(fromTemplate) && File.Exists(fromPath) && File.Exists(other));
        Assert.Equal(File.ReadAllBytes(fromPath), File.ReadAllBytes(fromTemplate));
        Assert.NotEqual(File.ReadAllBytes(fromPath), File.ReadAllBytes(other));
    }

    [Theory]
    [InlineData("welcome")]
    [InlineData("folder")]
    [InlineData("ready")]
    [InlineData("maint")]
    [InlineData("progress")]
    [InlineData("ok")]
    public void NativePreviewKeepsAProductNameThatStartsWithADigitInOrderInHebrew(string page)
    {
        // The product "3-Axis Mill Controller" next to Hebrew text must be drawn exactly like the same name that is already marked as one
        // left to right run (U+202A ... U+202C): the handler isolates it itself, so digit, hyphen and words do not jump.
        if (PreviewDll() is not { } dll)
        {
            return;
        }

        const string folder = "C:\\Program Files\\Contoso\\3-Axis Mill Controller\\";
        var plain = Render(dll, "plain-" + page, page, "he", "3-Axis Mill Controller", folder);
        var marked = Render(dll, "marked-" + page, page, "he", "\u202A3-Axis Mill Controller\u202C", folder);

        Assert.Equal(File.ReadAllBytes(marked), File.ReadAllBytes(plain));
    }
}
