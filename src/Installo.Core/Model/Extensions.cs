namespace Installo.Core.Model;

/// <summary>Which installer UI the package shows during a full-UI install.</summary>
public enum UiStyle
{
    /// <summary>Embedded modern UI (Direct2D), falling back to the classic dialogs if it cannot load.</summary>
    Modern,
    /// <summary>Classic Windows Installer dialogs only.</summary>
    Classic,
    /// <summary>No dialogs: a basic progress bar only (still supports /qn).</summary>
    None,
}

/// <summary>Installer UI settings (YAML <c>ui:</c>).</summary>
/// <param name="Style">Which UI to show.</param>
/// <param name="Logo">PNG shown by the modern UI, relative to the YAML file.</param>
/// <param name="LaunchAfterInstall">Installed file (relative to INSTALLDIR) offered as "Launch now" on the finish page.</param>
public sealed record UiSpec(UiStyle Style = UiStyle.Modern, string? Logo = null, string? LaunchAfterInstall = null)
{
    /// <summary>Modern UI with no logo and no launch option.</summary>
    public static UiSpec Default { get; } = new();
}

/// <summary>Code signing settings (YAML <c>signing:</c>). Secrets are never stored here, only env var names.</summary>
/// <param name="Provider">certificateStore, pfxFile, azureArtifactSigning or command.</param>
/// <param name="Thumbprint">Certificate thumbprint (certificateStore).</param>
/// <param name="MachineStore">Use the machine store instead of the user store (certificateStore).</param>
/// <param name="PfxFile">PFX path relative to the YAML file (pfxFile).</param>
/// <param name="PfxPasswordEnv">Name of the env var holding the PFX password (pfxFile).</param>
/// <param name="Endpoint">Artifact Signing endpoint URL.</param>
/// <param name="Account">Artifact Signing account name.</param>
/// <param name="CertificateProfile">Artifact Signing certificate profile name.</param>
/// <param name="Command">External command template with <c>{file}</c> (command).</param>
/// <param name="TimestampUrl">RFC 3161 timestamp server; null picks the provider default.</param>
/// <param name="SignFiles">Also sign unsigned binaries before they are packaged (default true).</param>
public sealed record SigningSpec(
    string Provider,
    string? Thumbprint = null,
    bool MachineStore = false,
    string? PfxFile = null,
    string? PfxPasswordEnv = null,
    string? Endpoint = null,
    string? Account = null,
    string? CertificateProfile = null,
    string? Command = null,
    string? TimestampUrl = null,
    bool SignFiles = true);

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
}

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

/// <summary>A Windows Firewall rule added on install and removed on uninstall (YAML <c>firewall:</c>).</summary>
/// <param name="Name">Rule display name.</param>
/// <param name="Program">Installed program (relative to INSTALLDIR); null for a port-only rule.</param>
/// <param name="Port">Port or range, for example <c>8080</c> or <c>5000-5010</c>.</param>
/// <param name="Protocol">tcp, udp or any.</param>
/// <param name="Direction">in or out.</param>
/// <param name="Profiles">all, or a comma list of domain, private, public.</param>
/// <param name="RemoteAddresses">Scope, for example <c>LocalSubnet</c>; null means any.</param>
/// <param name="Feature">Feature id; null means the main feature.</param>
public sealed record FirewallSpec(
    string Name,
    string? Program = null,
    string? Port = null,
    string Protocol = "tcp",
    string Direction = "in",
    string Profiles = "all",
    string? RemoteAddresses = null,
    string? Feature = null);

/// <summary>An http.sys URL reservation (YAML <c>urlReservations:</c>).</summary>
/// <param name="Url">For example <c>http://+:8080/</c>.</param>
/// <param name="Account">Account allowed to listen; defaults to the first service account.</param>
public sealed record UrlReservationSpec(string Url, string? Account = null);

/// <summary>A scheduled task registered from a Task Scheduler XML file (YAML <c>scheduledTasks:</c>).</summary>
/// <param name="Path">Task folder and name, for example <c>\Acme\Updater</c>.</param>
/// <param name="Definition">Task XML file relative to the YAML file.</param>
public sealed record ScheduledTaskModel(string Path, string Definition);

/// <summary>Kind of config file edited by <see cref="ConfigEditSpec"/>.</summary>
public enum ConfigFormat
{
    /// <summary>JSON, addressed with a JSON pointer (<c>/Logging/Level</c>).</summary>
    Json,
    /// <summary>XML, addressed with XPath 1.0.</summary>
    Xml,
}

/// <summary>Sets a value in an installed config file (YAML <c>configEdits:</c>).</summary>
/// <param name="File">Installed file relative to INSTALLDIR.</param>
/// <param name="Format">json or xml (inferred from the extension when omitted).</param>
/// <param name="Path">JSON pointer or XPath.</param>
/// <param name="Value">Value; may reference properties like <c>[DB_SERVER]</c>.</param>
/// <param name="Type">JSON only: string, number, boolean, null or raw.</param>
public sealed record ConfigEditSpec(string File, ConfigFormat Format, string Path, string Value, string Type = "string");

/// <summary>What a <see cref="PermissionSpec"/> applies to.</summary>
public enum PermissionTarget
{
    /// <summary>An installed folder or file (path relative to INSTALLDIR, or a [Property] path).</summary>
    Path,
    /// <summary>A registry key (<c>HKLM\Software\Acme</c>).</summary>
    Registry,
    /// <summary>A service installed by the package.</summary>
    Service,
}

/// <summary>Permissions granted on install (YAML <c>permissions:</c>).</summary>
/// <param name="Target">Path, Registry or Service.</param>
/// <param name="Name">The path, key or service name.</param>
/// <param name="Grants">
/// Account to rights. Each right is a simple level (read, modify, full for files and registry; start-stop, full for services) or a detailed
/// right such as <c>genericRead</c>, <c>readData</c>, <c>setValue</c> or <c>serviceStart</c>. Empty when <paramref name="Sddl"/> is used.
/// </param>
/// <param name="Sddl">Raw SDDL written as is into MsiLockPermissionsEx; mutually exclusive with <paramref name="Grants"/>. SYSTEM and Administrators are not added.</param>
public sealed record PermissionSpec(PermissionTarget Target, string Name, IReadOnlyDictionary<string, IReadOnlyList<string>> Grants, string? Sddl = null)
{
    /// <summary>Creates a spec where each account has exactly one simple level or right (the original single-right form).</summary>
    public PermissionSpec(PermissionTarget target, string name, IReadOnlyDictionary<string, string> grants, string? sddl = null)
        : this(target, name, grants.ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[g.Value], StringComparer.Ordinal), sddl)
    {
    }
}
