namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the font and certificate features: INS1080-INS1083 (YAML), INS3120-INS3127 (builder), INS4120-INS4123 (security lint).</summary>
public static class FontCertificateCodes
{
    /// <summary>A font file has an extension other than .ttf, .otf or .ttc, or a wildcard in the extension.</summary>
    public const string FontExtension = "INS1080";

    /// <summary>A certificate file has an extension Installo cannot read (use .cer, .crt, .pem, .der, .pfx or .p12).</summary>
    public const string CertificateExtension = "INS1081";

    /// <summary>The name given as <c>passwordProperty</c> is not a valid public property name.</summary>
    public const string PasswordPropertyInvalid = "INS1082";

    /// <summary><c>passwordProperty</c> was set for a file that is not a PFX.</summary>
    public const string PasswordPropertyNotForCer = "INS1083";

    /// <summary>A font file is missing, unreadable or not a font.</summary>
    public const string FontFileProblem = "INS3120";

    /// <summary>Fonts cannot be installed by a dual-purpose package (the registration differs per scope).</summary>
    public const string FontScopeNotSupported = "INS3121";

    /// <summary>Two fonts would be installed with the same file name.</summary>
    public const string FontDuplicate = "INS3122";

    /// <summary>A certificate file is missing, unreadable, not a certificate, or the PFX is not a valid PKCS#12 file.</summary>
    public const string CertificateFileProblem = "INS3123";

    /// <summary>A LocalMachine certificate store needs a per-machine package.</summary>
    public const string CertificateNeedsPerMachine = "INS3124";

    /// <summary>The same certificate is listed twice for the same store.</summary>
    public const string CertificateDuplicate = "INS3125";

    /// <summary>The PFX password property is also defined in <c>properties</c> (that would store the password in the MSI), or is reserved.</summary>
    public const string CertificatePasswordPropertyClash = "INS3126";

    /// <summary>A certificate entry could not be turned into installer rows.</summary>
    public const string CertificateInvalid = "INS3127";

    /// <summary>Warning: a certificate is added to LocalMachine\Root, so the whole machine trusts everything it signs.</summary>
    public const string CertificateRootStore = "INS4120";

    /// <summary>Warning: a CurrentUser certificate in a per-machine package is added for the installing user only.</summary>
    public const string CertificateCurrentUserInMachinePackage = "INS4121";

    /// <summary>Warning: a certificate is added to CurrentUser\Root, which makes Windows show a security prompt.</summary>
    public const string CertificateCurrentUserRoot = "INS4122";

    /// <summary>Warning: a PFX (private key, protected only by its password) is stored inside the MSI.</summary>
    public const string CertificatePfxInPackage = "INS4123";
}
