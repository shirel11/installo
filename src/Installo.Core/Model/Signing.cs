namespace Installo.Core.Model;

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
