using System.Text;
using Installo.Core.Build.Ui;
using Installo.Core.Model;

namespace Installo.Core.Build.EmbeddedUi;

/// <summary>
/// What the embedded installer UI shows for a project, derived the same way the build derives it: product identity, the
/// default install folder, the logo, the license (converted to RTF exactly like the build does) and the <c>pages.json</c>
/// of the custom pages. Used by the editor preview so that it draws the real project instead of sample text.
/// </summary>
/// <param name="ProductName">Product name.</param>
/// <param name="Version">Product version as written in the YAML (a from-assembly version shows as 0.0.0).</param>
/// <param name="Manufacturer">Manufacturer.</param>
/// <param name="InstallDir">Default install folder as the folder page shows it, with a trailing backslash.</param>
/// <param name="NeedsElevation">True when installing needs administrator rights (the shield on the Install button).</param>
/// <param name="Hebrew">True when the product language is Hebrew.</param>
/// <param name="Style">The <c>ui.style</c> of the project.</param>
/// <param name="LogoPath">Full path of an existing <c>ui.logo</c> as a .png (converted when the file is another image type), or null.</param>
/// <param name="LicenseRtf">The license as RTF bytes, or null when there is no usable license.</param>
/// <param name="PagesJson">The page definition the build embeds (version 2 when blocks or screen edits are used), or null when the project has neither custom pages nor screen edits.</param>
/// <param name="PageIds">Ids of the custom pages.</param>
/// <param name="Warnings">Resources that were named in the YAML but could not be used (missing logo or license).</param>
/// <param name="ImagePaths">Full paths of the images of the blocks in <c>pages.json</c>: the file at index i is the resource <c>img{i}</c>. Null or empty when there are none.</param>
public sealed record EmbeddedUiPreviewData(
    string ProductName,
    string Version,
    string Manufacturer,
    string InstallDir,
    bool NeedsElevation,
    bool Hebrew,
    UiStyle Style,
    string? LogoPath,
    byte[]? LicenseRtf,
    byte[]? PagesJson,
    IReadOnlyList<string> PageIds,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string>? ImagePaths = null)
{
    private const long MaxLicenseBytes = 2 * 1024 * 1024;

    /// <summary>Culture name of the product language (<c>en</c>, <c>de</c> ...); <c>en</c> when the language is unknown.</summary>
    public string Culture { get; init; } = "en";

    /// <summary>True when the product language is written right to left.</summary>
    public bool Rtl { get; init; }

    /// <summary>Text of the strings resource the build embeds for the product language (see <see cref="EmbeddedStrings"/>), or null when the handler's built-in text is used.</summary>
    public string? StringsText { get; init; }

    /// <summary>Path of <c>ui.launchAfterInstall</c> below the install folder (the success screen offers to start it), or null when none is set.</summary>
    public string? LaunchPath { get; init; }

    /// <summary>Full source paths of the files that <c>open: ${asset:...}</c> carries in the installer, in resource order (the file at index i is <c>doc{i}</c> plus its extension).</summary>
    public IReadOnlyList<string> BundledPaths { get; init; } = [];

    /// <summary>Full paths of the PowerShell files of <c>script</c> checks, in resource order (the file at index i is <c>chk{i}.ps1</c>).</summary>
    public IReadOnlyList<string> CheckScriptPaths { get; init; } = [];

    /// <summary>
    /// The steps in the order they run for a first install, for the simulated progress screen of the trial: the stage (0, 1, 2), the phases they run in, and the
    /// text the progress screen shows (the <c>status</c> with <c>${text:key}</c> references kept, or a default description with <c>[PROPERTY]</c> references).
    /// </summary>
    public IReadOnlyList<TrialStep> Steps { get; init; } = [];

    /// <summary>The files the project installs: path below the install folder (backslashes, as the build writes it) to the full source path. Used by the interactive trial to open an installed file from the build machine.</summary>
    public IReadOnlyDictionary<string, string> InstalledFiles { get; init; } = new Dictionary<string, string>();

    /// <summary>The project's <c>ui.accent</c> as <c>#RRGGBB</c>, or null to use the Windows accent color.</summary>
    public string? Accent { get; init; }

    /// <summary>The project's <c>ui.strings</c> (culture to key to text), or null.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Overrides { get; init; }

    /// <summary>The project texts (<c>texts</c>), resolved by the installer UI for the chosen language, or null.</summary>
    public IReadOnlyList<TextSpec>? Texts { get; init; }

    /// <summary>
    /// Text of the strings resource for a language (<c>en</c>, <c>he</c>, <c>de</c> ...) with the project's <c>ui.strings</c> applied
    /// (the project may be null for sample text); null when the handler's built-in text is enough.
    /// </summary>
    public static string? StringsFor(string culture, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? overrides,
        IReadOnlyList<TextSpec>? texts = null, string? defaultCulture = null)
    {
        var language = UiLanguages.Find(culture) ?? UiLanguages.Find(UiLanguages.English)!;
        return EmbeddedStrings.Create(language, overrides?.GetValueOrDefault(language.Culture), always: false, texts, defaultCulture);
    }

    /// <summary>All languages a preview can be drawn in: the project's <c>ui.languages</c>, or just the product language.</summary>
    public IReadOnlyList<string> Languages { get; init; } = ["en"];

    /// <summary>Derives the preview data. Never throws for a missing or unreadable logo or license: they are left out and listed in <see cref="Warnings"/>.</summary>
    /// <param name="project">The parsed project. Relative paths resolve against <see cref="InstalloProject.ProjectDirectory"/>.</param>
    public static EmbeddedUiPreviewData Create(InstalloProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var warnings = new List<string>();
        var spec = project.Ui;

        var layout = InstallLayout.Parse(project, _ => { });
        var installDir = layout is null ? string.Empty : FolderOf(layout);
        var elevation = project.Scope != InstallScope.PerUser && (layout?.NeedsElevation ?? true);

        string? logo = null;
        if (!string.IsNullOrWhiteSpace(spec.Logo))
        {
            var full = Resolve(project.ProjectDirectory, spec.Logo);
            if (ImageFiles.IsSupported(full) && File.Exists(full))
            {
                logo = ImageFiles.ToPngPath(full, out var logoError);
                if (logo is null)
                {
                    warnings.Add($"ui.logo {logoError}");
                }
            }
            else
            {
                warnings.Add($"ui.logo '{spec.Logo}' is not an existing image of type {ImageFiles.SupportedTypes}.");
            }
        }

        var license = LoadLicense(project, warnings);
        var edited = UiBlocks.Used(project.Pages, spec, project.Features);
        var pages = project.Pages.Count == 0 && !edited && project.Checks.Count == 0
            ? null
            : PackagePlanner.PagesJson(project.Pages, spec, project.ProjectDirectory, project.Features, null, null, project.Checks);
        var images = edited ? UiBlocks.ImagePaths(project.Pages, spec, project.ProjectDirectory).Select(i => ImageFiles.IsSupported(i) && File.Exists(i) ? ImageFiles.ToPngPath(i, out _) ?? i : i).ToList() : [];
        return new EmbeddedUiPreviewData(
            project.Product.Name,
            project.Product.Version.ToString(),
            project.Product.Manufacturer,
            installDir,
            elevation,
            project.Product.Language == UiLanguages.Hebrew,
            spec.Style,
            logo,
            license,
            pages,
            [.. project.Pages.Select(p => p.Id)],
            warnings,
            images)
        {
            Culture = UiLanguages.Find(project.Product.Language)?.Culture ?? "en",
            Rtl = UiLanguages.IsRtl(project.Product.Language),
            Overrides = project.Ui.Strings,
            Texts = project.Texts.Count == 0 ? null : project.Texts,
            Accent = project.Ui.Accent,
            LaunchPath = string.IsNullOrWhiteSpace(project.Ui.LaunchAfterInstall) ? null : Names.NormalizeRelative(project.Ui.LaunchAfterInstall),
            StringsText = StringsFor(UiLanguages.Find(project.Product.Language)?.Culture ?? "en", project.Ui.Strings, project.Texts, UiLanguages.Find(project.Product.Language)?.Culture ?? "en"),
            Languages = project.Ui.Languages is { Count: > 0 } l ? l : [UiLanguages.Find(project.Product.Language)?.Culture ?? "en"],
            BundledPaths = edited ? UiBlocks.BundledPaths(project.Pages, spec, project.ProjectDirectory) : [],
            CheckScriptPaths = PackagePlanner.CheckScriptPaths(project.Pages, spec, project.Checks, project.ProjectDirectory),
            Steps = [.. project.Steps.OrderBy(s => (int)s.At).Select(TrialStep.From)],
            InstalledFiles = InstalledFilesOf(project),
        };
    }

    // The files of the project as the build lays them out; problems are not reported here (the build reports them).
    private static Dictionary<string, string> InstalledFilesOf(InstalloProject project)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var features = project.Features.Count == 0 ? [FeatureSpec.ImplicitId] : project.Features.Select(f => f.Id).ToList();
            foreach (var file in Harvester.Harvest(project, features[0], features.ToHashSet(StringComparer.Ordinal), _ => { }))
            {
                result[file.RelPath] = file.SourcePath;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // an unreadable source folder: the trial then cannot open installed files, nothing else changes
        }

        return result;
    }

    private static string Resolve(string projectDirectory, string path) =>
        Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(projectDirectory, path));

    /// <summary>Same rules as the build: .rtf as is, .md and .txt converted.</summary>
    private static byte[]? LoadLicense(InstalloProject project, List<string> warnings)
    {
        var name = project.Product.License;
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var full = Resolve(project.ProjectDirectory, name);
        var extension = Path.GetExtension(full).ToLowerInvariant();
        if (!File.Exists(full) || extension is not (".rtf" or ".md" or ".markdown" or ".txt"))
        {
            warnings.Add($"product.license '{name}' is not an existing .rtf, .md or .txt file.");
            return null;
        }

        try
        {
            if (new FileInfo(full).Length > MaxLicenseBytes)
            {
                warnings.Add($"product.license '{name}' is larger than {MaxLicenseBytes / (1024 * 1024)} MB.");
                return null;
            }

            if (extension == ".rtf")
            {
                return File.ReadAllBytes(full);
            }

            var text = File.ReadAllText(full);
            return Encoding.ASCII.GetBytes(extension == ".txt" ? Ui.LicenseRtf.FromPlainText(text) : Ui.LicenseRtf.FromMarkdown(text));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.Add($"product.license '{name}' could not be read: {ex.Message}");
            return null;
        }
    }

    /// <summary>The folder the install directory template resolves to on this machine (the real UI gets it from Windows Installer costing).</summary>
    private static string FolderOf(InstallLayout layout)
    {
        var root = layout.Root switch
        {
            "ProgramFilesFolder" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            "ProgramFiles64Folder" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "CommonFilesFolder" => Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFilesX86),
            "CommonFiles64Folder" => Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
            "CommonAppDataFolder" => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "AppDataFolder" => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            _ => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        };
        return Path.Combine([root, .. layout.Segments]).TrimEnd('\\') + "\\";
    }
}

/// <summary>One step as the simulated progress screen of the trial shows it (nothing is done).</summary>
/// <param name="Stage">0 before the files, 1 after the files, 2 end.</param>
/// <param name="Phases">The phases the step runs in (install, upgrade, repair, uninstall).</param>
/// <param name="Text">The progress text.</param>
public sealed record TrialStep(int Stage, IReadOnlyList<string> Phases, string Text)
{
    internal static TrialStep From(StepSpec step) =>
        new((int)step.At, [.. step.On.Select(p => p.ToString().ToLowerInvariant())], string.IsNullOrWhiteSpace(step.Status) ? Describe(step) : step.Status);

    /// <summary>The default one line description of a step, with <c>[PROPERTY]</c> references.</summary>
    public static string Describe(StepSpec step) => step.Kind switch
    {
        StepKind.Copy => $"Copying {step.Target} to {step.To}",
        StepKind.CreateFolder => $"Creating the folder {step.Target}",
        StepKind.Delete => $"Deleting {step.Target}",
        StepKind.WriteFile => $"Writing {step.Target}",
        StepKind.Run => $"Running {step.Target}",
        _ => $"Closing {step.Target}",
    };
}
