namespace Installo.Core.Import;

/// <summary>Diagnostic codes produced by the importers (INS9xxx).</summary>
public static class ImportCodes
{
    /// <summary>The source file or folder does not exist, or holds no WiX source.</summary>
    public const string SourceNotFound = "INS9001";
    /// <summary>A WiX source file is not well-formed XML.</summary>
    public const string InvalidXml = "INS9002";
    /// <summary>A preprocessor variable could not be resolved and was left as written.</summary>
    public const string UnresolvedVariable = "INS9003";
    /// <summary>A preprocessor include or conditional could not be processed exactly.</summary>
    public const string PreprocessorApproximated = "INS9004";
    /// <summary>Something was imported approximately; check the import report.</summary>
    public const string Approximated = "INS9010";
    /// <summary>Something could not be mapped to Installo; check the import report.</summary>
    public const string NotMapped = "INS9011";
    /// <summary>Required information was missing in the source and a value was generated.</summary>
    public const string GeneratedValue = "INS9012";
    /// <summary>The source holds no product, package or bundle that can be imported (for example a merge module).</summary>
    public const string NothingToImport = "INS9040";
    /// <summary>A table or stream of the MSI could not be read.</summary>
    public const string MsiReadFailed = "INS9020";
    /// <summary>A file of the MSI could not be extracted from its cabinet or source folder.</summary>
    public const string FileNotExtracted = "INS9021";
    /// <summary>The UpgradeCode of the MSI was kept; changing it would break upgrades of installed copies.</summary>
    public const string UpgradeCodeKept = "INS9022";
    /// <summary>The source file is not a valid Inno Setup script or Visual Studio setup project (for example unbalanced braces).</summary>
    public const string SourceMalformed = "INS9050";
    /// <summary>The UpgradeCode was taken from the Inno Setup AppId; installed Inno copies are not upgraded by the MSI.</summary>
    public const string UpgradeCodeFromAppId = "INS9051";
    /// <summary>The generated YAML does not parse; this is a bug in the importer.</summary>
    public const string GeneratedYamlInvalid = "INS9030";

    /// <summary>The repackage capture file is missing or is not valid JSON.</summary>
    public const string CaptureUnreadable = "INS9501";
    /// <summary>The capture holds no installed files, so there is nothing to package.</summary>
    public const string NothingCaptured = "INS9502";
    /// <summary>The installer asked for a restart, so some changes may only be complete after a reboot.</summary>
    public const string RebootPending = "INS9520";
    /// <summary>The installer ended with an exit code other than 0, 1641 or 3010, so the capture may be incomplete.</summary>
    public const string InstallerExitCode = "INS9521";
    /// <summary>The installer or its child processes did not finish before the timeout, so the capture may be incomplete.</summary>
    public const string InstallerTimedOut = "INS9522";
    /// <summary>The generated repackage YAML does not parse; this is a bug in the converter.</summary>
    public const string RepackageYamlInvalid = "INS9530";
}
