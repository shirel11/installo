using System.Diagnostics;
using System.Text;
using Installo.Core.Build.Ui;

namespace Installo.Core.Build.EmbeddedUi;

/// <summary>Which kind of setup the interactive trial plays.</summary>
public enum TrialMode
{
    /// <summary>A new install.</summary>
    Install,

    /// <summary>An upgrade: an older version was found (the upgrade notice, the flow <c>upgrade</c>, <c>INSTALLO_OLDER_FOUND</c>, a previous folder).</summary>
    Upgrade,
}

/// <summary>The result of <see cref="TrialLauncher.Start"/>.</summary>
/// <param name="Started">True when the trial window is on screen.</param>
/// <param name="Error">Why it did not start, or null.</param>
/// <param name="Process">The process that shows the window (wait for it to learn that the user closed the window), or null.</param>
public sealed record TrialStartResult(bool Started, string? Error, Process? Process);

/// <summary>
/// The interactive trial of the installer UI (<c>installo try</c>, the editor command "try the installer"): the real native window with the real
/// pages, navigation, validation and rules of the project, run by the developer preview DLL in a separate <c>rundll32</c> process. Nothing is
/// installed and nothing on the machine changes: the progress screen is simulated, a <c>run</c> shows a notice instead of starting a program, an
/// <c>open</c> of an installed file opens the source file of the project, and a bundled file is opened from its source. Only one trial window
/// exists at a time: a new one asks the previous one (in any process) to close.
/// </summary>
public static class TrialLauncher
{
    private const string ExportName = "PreviewEmbeddedUI";
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The translated word shown in the window title and the notice shown instead of starting a program ({0} is the file and arguments).</summary>
    private static readonly Dictionary<string, (string Suffix, string Notice)> Texts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = ("trial", "Trial: would start {0}"),
        ["he"] = ("ניסיון", "ניסיון: היה מופעל {0}"),
        ["de"] = ("Test", "Test: würde {0} starten"),
        ["fr"] = ("essai", "Essai : {0} serait lancé"),
        ["es"] = ("prueba", "Prueba: se iniciaría {0}"),
        ["it"] = ("prova", "Prova: verrebbe avviato {0}"),
        ["pt-BR"] = ("teste", "Teste: iniciaria {0}"),
        ["ru"] = ("пробный запуск", "Пробный запуск: был бы запущен {0}"),
        ["ar"] = ("تجربة", "تجربة: سيتم تشغيل {0}"),
        ["ja"] = ("試用", "試用: {0} を起動します"),
        ["zh-CN"] = ("试用", "试用：将启动 {0}"),
    };

    /// <summary>Translated title suffix and "would start" notice of a language (English for an unknown one).</summary>
    public static (string Suffix, string Notice) TextsFor(string culture) => Texts.TryGetValue(culture, out var found) ? found : Texts["en"];

    /// <summary>
    /// Opens the trial window and returns when it is on screen (or when it failed). Never throws for a missing DLL or a window that does not open:
    /// the reason is in <see cref="TrialStartResult.Error"/>.
    /// </summary>
    /// <param name="project">What the UI shows; <see cref="EmbeddedUiPreviewData.Create"/>.</param>
    /// <param name="mode">A new install or an upgrade.</param>
    /// <param name="language">Culture of the language to play (a language of the installer; see docs/languages.md), or null for the product language.</param>
    /// <param name="dark">Dark theme (null follows Windows).</param>
    /// <param name="platform">x86 or x64, or null for the platform of this machine.</param>
    public static TrialStartResult Start(EmbeddedUiPreviewData project, TrialMode mode, string? language = null, bool? dark = null, string? platform = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var lang = UiLanguages.Parse(language ?? project.Culture);
        if (lang is null)
        {
            return new TrialStartResult(false, $"language must be one of: {string.Join(", ", UiLanguages.All.Select(l => l.Culture))}.", null);
        }

        platform ??= Environment.Is64BitOperatingSystem ? "x64" : "x86";
        var dll = EmbeddedUiLocator.FindDll(platform, preview: true);
        if (dll is null)
        {
            return new TrialStartResult(false, $"The embedded UI preview DLL ({platform}) was not found. Build it with: src\\Native\\EmbeddedUi\\build-native.ps1", null);
        }

        if (!HasExport(dll.FullName))
        {
            return new TrialStartResult(false, $"'{dll.FullName}' was built without the preview export. Rebuild it with: src\\Native\\EmbeddedUi\\build-native.ps1", null);
        }

        var folder = ScratchFolder();
        Directory.CreateDirectory(folder);
        var config = WriteConfig(folder, project, mode, lang, dark);
        var process = new Process
        {
            StartInfo = new ProcessStartInfo(Rundll32(platform), $"\"{dll.FullName}\",{ExportName} trial=1 config={config}") { UseShellExecute = false },
        };
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new TrialStartResult(false, $"The trial window could not be started: {ex.Message}", null);
        }

        var deadline = DateTime.UtcNow + StartTimeout;
        while (DateTime.UtcNow < deadline)
        {
            if (process.HasExited)
            {
                return new TrialStartResult(false, $"The trial window ended before it opened (exit code {process.ExitCode}).", null);
            }

            process.Refresh();
            if (process.MainWindowHandle != IntPtr.Zero)
            {
                return new TrialStartResult(true, null, process);
            }

            Thread.Sleep(100);
        }

        return new TrialStartResult(false, $"The trial window did not open within {StartTimeout.TotalSeconds:0} seconds.", process);
    }

    private static string WriteConfig(string folder, EmbeddedUiPreviewData project, TrialMode mode, UiLanguage language, bool? dark)
    {
        var id = Guid.NewGuid().ToString("N");
        var (suffix, notice) = TextsFor(language.Culture);
        var lines = new List<string>
        {
            "product=" + OneLine(project.ProductName),
            "version=" + OneLine(project.Version),
            "vendor=" + OneLine(project.Manufacturer),
            "lang=" + language.Culture,
            "rtl=" + (UiLanguages.IsRtl(language.Lcid) ? 1 : 0),
            "shield=" + (project.NeedsElevation ? 1 : 0),
            "trialsuffix=" + OneLine(suffix),
            "trialnotice=" + OneLine(notice),
        };
        if (project.InstallDir.Length > 0)
        {
            lines.Add("dir=" + OneLine(project.InstallDir));
        }

        if (dark is { } d)
        {
            lines.Add("dark=" + (d ? 1 : 0));
        }

        if (mode == TrialMode.Upgrade)
        {
            lines.Add("old=1");
        }

        if (project.Accent is not null)
        {
            lines.Add("accent=" + project.Accent);
        }

        if (project.LogoPath is not null)
        {
            lines.Add("logo=" + OneLine(project.LogoPath));
        }

        if (project.LaunchPath is not null)
        {
            lines.Add("launch=" + OneLine(project.LaunchPath));
        }

        if (project.LicenseRtf is not null)
        {
            var license = Path.Combine(folder, id + ".license.rtf");
            File.WriteAllBytes(license, project.LicenseRtf);
            lines.Add("license=" + license);
        }

        if (project.PagesJson is not null)
        {
            var pages = Path.Combine(folder, id + ".pages.json");
            File.WriteAllBytes(pages, project.PagesJson);
            lines.Add("pages=" + pages);
        }

        for (var i = 0; i < (project.ImagePaths?.Count ?? 0); i++)
        {
            lines.Add($"img{i}=" + OneLine(project.ImagePaths![i]));
        }

        for (var i = 0; i < project.BundledPaths.Count; i++)
        {
            lines.Add($"{UiBlocks.BundledName(i, project.BundledPaths[i])}=" + OneLine(project.BundledPaths[i]));
        }

        for (var i = 0; i < project.CheckScriptPaths.Count; i++)
        {
            lines.Add($"{PackagePlanner.CheckScriptName(i)}=" + OneLine(project.CheckScriptPaths[i]));
        }

        // the simulated progress screen: one line per step of this kind of setup, step0=text, step1=text ... in the order the steps run (a ${text:key} in the text is resolved by the window)
        var stepNumber = 0;
        foreach (var step in project.Steps.Where(s => s.Phases.Contains(mode == TrialMode.Upgrade ? "upgrade" : "install")).OrderBy(s => s.Stage))
        {
            lines.Add($"step{stepNumber++}=" + OneLine(step.Text));
        }

        foreach (var (relative, source) in project.InstalledFiles)
        {
            lines.Add("file:" + OneLine(relative).ToLowerInvariant() + "=" + OneLine(source));
        }

        if (EmbeddedUiPreviewData.StringsFor(language.Culture, project.Overrides, project.Texts, project.Culture) is { } strings)
        {
            var file = Path.Combine(folder, id + ".strings.txt");
            File.WriteAllText(file, strings, new UTF8Encoding(false));
            lines.Add("strings=" + file);
        }

        var config = Path.Combine(folder, id + ".cfg");
        File.WriteAllLines(config, lines, new UTF8Encoding(false));
        return config;
    }

    private static string OneLine(string value) => value.Replace('\r', ' ').Replace('\n', ' ');

    // The DLL splits its command line at spaces, so the config path cannot contain one.
    private static string ScratchFolder()
    {
        var temp = Path.Combine(Path.GetTempPath(), "installo-trial");
        if (!temp.Contains(' '))
        {
            return temp;
        }

        var common = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Installo", "trial");
        return common.Contains(' ') ? throw new IOException("No temporary folder without spaces in its path is available for the trial.") : common;
    }

    private static string Rundll32(string platform)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var wow = Path.Combine(windows, "SysWOW64", "rundll32.exe");
        return platform == "x86" && File.Exists(wow) ? wow : Path.Combine(windows, "System32", "rundll32.exe");
    }

    private static bool HasExport(string path) => File.ReadAllBytes(path).AsSpan().IndexOf(Encoding.ASCII.GetBytes(ExportName + "W")) >= 0;
}
