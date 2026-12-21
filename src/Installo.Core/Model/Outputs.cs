namespace Installo.Core.Model;

/// <summary>Extra deployment outputs (YAML <c>outputs:</c>).</summary>
/// <param name="Intune">Write a .intunewin package.</param>
/// <param name="Winget">Write winget manifests.</param>
/// <param name="WingetPackageId">Override for the winget PackageIdentifier.</param>
/// <param name="WingetInstallerUrl">Public download URL of the MSI for the winget manifest.</param>
/// <param name="Guide">Write the Markdown IT deployment guide.</param>
public sealed record OutputsSpec(
    bool Intune = false,
    bool Winget = false,
    string? WingetPackageId = null,
    string? WingetInstallerUrl = null,
    bool Guide = true)
{
    /// <summary>Write a software bill of materials (see <see cref="SbomFormat"/>).</summary>
    public bool Sbom { get; init; }

    /// <summary>SBOM format: CycloneDX 1.5 JSON (default), SPDX 2.3 JSON, or both.</summary>
    public SbomFormat SbomFormat { get; init; } = SbomFormat.CycloneDx;

    /// <summary>Write a PSAppDeployToolkit v4 template folder.</summary>
    public bool Psadt { get; init; }

    /// <summary>Write an answer file listing every public property, plus a script that passes it to msiexec.</summary>
    public bool Answers { get; init; }

    /// <summary>Also write the deployment guide as a PDF next to the Markdown guide (YAML <c>outputs.guide.pdf</c>).</summary>
    public bool GuidePdf { get; init; }

    /// <summary>Group Policy templates (ADMX and ADML) for the application's own settings; null writes none.</summary>
    public AdmxSpec? Admx { get; init; }

    /// <summary>MSIX package settings (YAML <c>outputs.msix</c>); null writes no MSIX.</summary>
    public MsixSpec? Msix { get; init; }
}

/// <summary>Settings of the MSIX output (YAML <c>outputs.msix</c>).</summary>
public sealed record MsixSpec
{
    /// <summary>Default capability: full trust (Desktop Bridge).</summary>
    public const string DefaultCapability = "runFullTrust";

    /// <summary>Default minimum Windows version: Windows 10 1809.</summary>
    public const string DefaultMinVersion = "10.0.17763.0";

    /// <summary>Package identity name; derived from manufacturer and product when null.</summary>
    public string? IdentityName { get; init; }

    /// <summary>
    /// Publisher distinguished name, for example <c>CN=Acme Ltd</c>. It must equal the subject of the signing certificate.
    /// Null means <c>CN=&lt;manufacturer&gt;</c>, with a warning.
    /// </summary>
    public string? Publisher { get; init; }

    /// <summary>Publisher name shown to users; the manufacturer when null.</summary>
    public string? PublisherDisplayName { get; init; }

    /// <summary>Capability names; <see cref="DefaultCapability"/> when empty.</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>Minimum Windows version (four parts); <see cref="DefaultMinVersion"/> when null.</summary>
    public string? MinVersion { get; init; }

    /// <summary>Where the installed files go in the package.</summary>
    public MsixLayout Layout { get; init; } = MsixLayout.Vfs;

    /// <summary>Other <c>.msix</c> files (paths relative to the YAML file) to put into one <c>.msixbundle</c> with this package.</summary>
    public IReadOnlyList<string> Bundle { get; init; } = [];

    /// <summary>Writes an <c>.appinstaller</c> file that points to the package, or null for none.</summary>
    public AppInstallerSpec? AppInstaller { get; init; }
}

/// <summary>Where the installed files go in an MSIX package (YAML <c>outputs.msix.layout</c>).</summary>
public enum MsixLayout
{
    /// <summary>Below <c>VFS</c>, in the folder that matches the install folder (for example <c>VFS\ProgramFilesX64\Acme\Notes</c>).</summary>
    Vfs,

    /// <summary>At the package root, with the paths relative to the install folder.</summary>
    Root,
}

/// <summary>An App Installer file (YAML <c>outputs.msix.appInstaller</c>): Windows installs from it and checks it for updates.</summary>
/// <param name="Uri">Where the <c>.appinstaller</c> file itself will be published (https or a file share).</param>
/// <param name="PackageUri">Where the package will be published; null means the file name of the package next to <paramref name="Uri"/>.</param>
/// <param name="HoursBetweenUpdateChecks">Hours between update checks when the app starts (0 checks at every start).</param>
public sealed record AppInstallerSpec(string Uri, string? PackageUri = null, int HoursBetweenUpdateChecks = 24);

/// <summary>SBOM file format (YAML <c>outputs.sbomFormat</c>).</summary>
public enum SbomFormat
{
    /// <summary>CycloneDX 1.5 JSON.</summary>
    CycloneDx,

    /// <summary>SPDX 2.3 JSON.</summary>
    Spdx,

    /// <summary>Both files.</summary>
    Both,
}
