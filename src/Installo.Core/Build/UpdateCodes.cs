namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>updates</c> section: INS1250-INS1259 (YAML), INS3250-INS3259 (builder), INS4250-INS4259 (lint).</summary>
public static class UpdateCodes
{
    /// <summary><c>feed</c> is missing or is not an absolute https URL without user name or password.</summary>
    public const string InvalidFeed = "INS1250";

    /// <summary><c>channel</c> is not made of lower case letters, digits, '.', '_' and '-' (at most 32 characters, starting with a letter or digit).</summary>
    public const string InvalidChannel = "INS1251";

    /// <summary><c>publicKey</c> is missing, empty or contains control characters.</summary>
    public const string InvalidPublicKeyPath = "INS1252";

    /// <summary>The public key file could not be read, is not an ECDSA P-256 or RSA (2048 bits or more) PEM key, or is a private key.</summary>
    public const string PublicKeyUnusable = "INS3250";

    /// <summary>The updater (<c>Installo.Updater.exe</c>) was not found next to the tool.</summary>
    public const string UpdaterNotFound = "INS3251";

    /// <summary>The updater files could not be copied or the updater configuration could not be written.</summary>
    public const string UpdaterStageFailed = "INS3252";

    /// <summary>Warning: the product has no <c>signing</c> section, so the updater cannot check the Authenticode signature of the downloaded MSI. Only the feed signature and the SHA-256 protect it.</summary>
    public const string MsiNotSignedCheck = "INS4250";

    /// <summary>Warning: the updater files are packaged as found; they are not signed by this build.</summary>
    public const string UpdaterNotSigned = "INS4251";

    /// <summary>Warning: the package is per-user (or dual), so the updater and its configuration sit in a folder the user can write to.</summary>
    public const string UserWritableUpdater = "INS4252";
}
