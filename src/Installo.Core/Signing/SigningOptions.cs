namespace Installo.Core.Signing;

/// <summary>Where the signing certificate comes from.</summary>
public enum SigningProvider
{
    /// <summary>No signing is performed.</summary>
    None,
    /// <summary>A certificate in a Windows certificate store, selected by thumbprint.</summary>
    CertificateStore,
    /// <summary>A PFX file whose password is read from an environment variable.</summary>
    PfxFile,
    /// <summary>Azure Artifact Signing (formerly Trusted Signing) through the signtool dlib.</summary>
    AzureArtifactSigning,
    /// <summary>An arbitrary external command, for HSM or Key Vault tools.</summary>
    Command,
}

/// <summary>Settings for Authenticode signing. Digest is always SHA256.</summary>
public sealed record SigningOptions
{
    /// <summary>Marker meaning "pick the default timestamp server for the provider".</summary>
    public const string AutoTimestamp = "auto";

    /// <summary>Default RFC 3161 server for Azure Artifact Signing.</summary>
    public const string ArtifactSigningTimestampUrl = "http://timestamp.acs.microsoft.com";

    /// <summary>Default RFC 3161 server for every other provider.</summary>
    public const string DefaultTimestampUrl = "http://timestamp.digicert.com";

    /// <summary>Environment variable that points to the Artifact Signing dlib.</summary>
    public const string DlibEnvironmentVariable = "INSTALLO_ARTIFACT_SIGNING_DLIB";

    /// <summary>Which provider signs the files.</summary>
    public SigningProvider Provider { get; init; } = SigningProvider.None;

    /// <summary>SHA1 thumbprint of the certificate (CertificateStore).</summary>
    public string? Thumbprint { get; init; }

    /// <summary>Use the machine store (<c>/sm</c>) instead of the current user store (CertificateStore).</summary>
    public bool MachineStore { get; init; }

    /// <summary>Path to the PFX file (PfxFile).</summary>
    public string? PfxPath { get; init; }

    /// <summary>Name of the environment variable holding the PFX password. The password itself is never stored (PfxFile).</summary>
    public string? PfxPasswordEnvVar { get; init; }

    /// <summary>Artifact Signing endpoint URL, e.g. https://weu.codesigning.azure.net (AzureArtifactSigning).</summary>
    public string? Endpoint { get; init; }

    /// <summary>Artifact Signing account name (AzureArtifactSigning).</summary>
    public string? Account { get; init; }

    /// <summary>Artifact Signing certificate profile name (AzureArtifactSigning).</summary>
    public string? CertificateProfile { get; init; }

    /// <summary>Explicit path to the dlib. When null it is located through <see cref="DlibEnvironmentVariable"/> and known install folders (AzureArtifactSigning).</summary>
    public string? DlibPath { get; init; }

    /// <summary>Command template with a <c>{file}</c> placeholder, e.g. <c>mysigner.exe --sign {file}</c> (Command).</summary>
    public string? CommandTemplate { get; init; }

    /// <summary>
    /// RFC 3161 timestamp server. <see cref="AutoTimestamp"/> (the default) picks a server by provider;
    /// <c>null</c> disables timestamping (offline tests only, the signature then expires with the certificate).
    /// </summary>
    public string? TimestampUrl { get; init; } = AutoTimestamp;

    /// <summary>Signature description (<c>/d</c>).</summary>
    public string? Description { get; init; }

    /// <summary>Signature description URL (<c>/du</c>).</summary>
    public string? DescriptionUrl { get; init; }

    /// <summary>The timestamp URL after resolving the default, or null when timestamping is off.</summary>
    public string? EffectiveTimestampUrl =>
        TimestampUrl is null ? null
        : TimestampUrl != AutoTimestamp ? TimestampUrl
        : Provider == SigningProvider.AzureArtifactSigning ? ArtifactSigningTimestampUrl
        : DefaultTimestampUrl;
}
