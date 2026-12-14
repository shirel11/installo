namespace Installo.Core.Model;

/// <summary>A font file installed with the package (YAML <c>fonts:</c>). Per-machine packages register it in the Windows fonts folder, per-user packages in the user's font folder.</summary>
/// <param name="File">Font file (.ttf, .otf or .ttc) relative to the YAML file. May contain <c>*</c> and <c>?</c> to match several files in one folder.</param>
/// <param name="Title">Font title used for the registration; null reads it from the font file. Not allowed together with a wildcard.</param>
/// <param name="Feature">Feature id; null means the main feature.</param>
public sealed record FontSpec(string File, string? Title = null, string? Feature = null);

/// <summary>Windows certificate store a certificate is added to.</summary>
public enum CertificateStore
{
    /// <summary>Trusted Root Certification Authorities. Whatever this store trusts, the whole machine or user trusts.</summary>
    Root,

    /// <summary>Intermediate Certification Authorities.</summary>
    Ca,

    /// <summary>Personal store (certificates with a private key for the machine or the user).</summary>
    My,

    /// <summary>Trusted People.</summary>
    TrustedPeople,

    /// <summary>Trusted Publishers.</summary>
    TrustedPublisher,
}

/// <summary>Where the certificate store lives.</summary>
public enum CertificateLocation
{
    /// <summary>The machine store. Needs a per-machine package (administrator rights).</summary>
    LocalMachine,

    /// <summary>The store of the user who installs.</summary>
    CurrentUser,
}

/// <summary>A certificate added to a Windows certificate store on install and removed on uninstall (YAML <c>certificates:</c>).</summary>
/// <param name="File">Certificate file relative to the YAML file: .cer, .crt, .pem or .der (public certificate) or .pfx or .p12 (with private key).</param>
/// <param name="Store">The store.</param>
/// <param name="Location">LocalMachine or CurrentUser.</param>
/// <param name="PasswordProperty">PFX only: name of the public property (UPPER CASE) that holds the PFX password at install time. It is hidden in logs and never stored.</param>
/// <param name="Feature">Feature id; null means the main feature.</param>
public sealed record CertificateSpec(
    string File,
    CertificateStore Store,
    CertificateLocation Location = CertificateLocation.LocalMachine,
    string? PasswordProperty = null,
    string? Feature = null)
{
    /// <summary>Property that holds the PFX password when <see cref="PasswordProperty"/> is not set.</summary>
    public const string DefaultPasswordProperty = "CERT_PASSWORD";

    /// <summary>True for a .pfx or .p12 file name.</summary>
    public static bool IsPfxFile(string file) =>
        Path.GetExtension(file).ToLowerInvariant() is ".pfx" or ".p12";

    /// <summary>True for the file extensions a certificate may have.</summary>
    public static bool IsCertificateFile(string file) =>
        Path.GetExtension(file).ToLowerInvariant() is ".cer" or ".crt" or ".pem" or ".der" or ".pfx" or ".p12";
}
