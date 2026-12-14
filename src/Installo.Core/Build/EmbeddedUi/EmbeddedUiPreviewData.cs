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
/// <param name="LogoPath">Full path of an existing <c>ui.logo</c> .png, or null.</param>
/// <param name="LicenseRtf">The license as RTF bytes, or null when there is no usable license.</param>
/// <param name="PagesJson">The page definition the build embeds, or null when the project has no custom pages.</param>
/// <param name="PageIds">Ids of the custom pages.</param>
/// <param name="Warnings">Resources that were named in the YAML but could not be used (missing logo or license).</param>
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
    IReadOnlyList<string> Warnings)
{
    private const long MaxLicenseBytes = 2 * 1024 * 1024;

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
            if (full.EndsWith(".png", StringComparison.OrdinalIgnoreCase) && File.Exists(full))
            {
                logo = full;
            }
            else
            {
                warnings.Add($"ui.logo '{spec.Logo}' is not an existing .png file.");
            }
        }

        var license = LoadLicense(project, warnings);
        var pages = project.Pages.Count == 0 ? null : PackagePlanner.PagesJson(project.Pages);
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
            warnings);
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
