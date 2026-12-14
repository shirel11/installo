namespace Installo.Core.Bundle;

/// <summary>Diagnostic codes produced while building the bootstrapper bundle (INS3040 and up).</summary>
public static class BundleCodes
{
    /// <summary>The native bootstrapper (setup.exe stub) was not found.</summary>
    public const string BootstrapperMissing = "INS3040";
    /// <summary>The stub is not a PE file or is already signed (data must be appended before signing).</summary>
    public const string StubInvalid = "INS3041";
    /// <summary>A prerequisite id is not in the catalog.</summary>
    public const string UnknownPrerequisite = "INS3042";
    /// <summary>A catalog entry has no download for the project platform.</summary>
    public const string PlatformUnsupported = "INS3043";
    /// <summary>Downloading a payload failed.</summary>
    public const string DownloadFailed = "INS3044";
    /// <summary>A downloaded payload does not match its pinned SHA-256.</summary>
    public const string HashMismatch = "INS3045";
    /// <summary>A downloaded payload is not signed by an accepted publisher.</summary>
    public const string SignatureRejected = "INS3046";
    /// <summary>The MSI to embed does not exist.</summary>
    public const string MsiMissing = "INS3047";
    /// <summary>Writing the bundle failed.</summary>
    public const string WriteFailed = "INS3048";

    /// <summary>Warning: a custom prerequisite has no detect rules, so it cannot be verified and is always installed.</summary>
    public const string CustomWithoutDetect = "INS3049";
    /// <summary>The source file of a custom prerequisite does not exist.</summary>
    public const string SourceMissing = "INS3060";
    /// <summary>A custom prerequisite downloads from a url but has no sha256 pin.</summary>
    public const string UrlWithoutSha256 = "INS3061";
    /// <summary>The .inf of a driver prerequisite does not exist.</summary>
    public const string DriverInfMissing = "INS3062";
    /// <summary>A driver prerequisite has no .cat catalog file next to the .inf.</summary>
    public const string DriverCatalogMissing = "INS3063";
    /// <summary>Warning: the driver catalog is not Authenticode signed (fails on Secure Boot machines).</summary>
    public const string DriverCatalogUnsigned = "INS3064";
    /// <summary>A catalog download without a pinned SHA-256 has no accepted signers or no expected product, so setup.exe could not verify it.</summary>
    public const string UnpinnedNotVerifiable = "INS3065";
}
