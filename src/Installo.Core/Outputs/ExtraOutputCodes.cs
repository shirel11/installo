namespace Installo.Core.Outputs;

/// <summary>Diagnostic codes of the SBOM, PSADT and answer file outputs (INS6301 to INS6349).</summary>
public static class ExtraOutputCodes
{
    /// <summary>Warning: <c>outputs.winget</c> is on but no installer URL is set (INS6001).</summary>
    public const string WingetMissingUrl = "INS6001";

    /// <summary>Warning: installed files could not be listed or hashed for the SBOM.</summary>
    public const string SbomFilesUnavailable = "INS6301";

    /// <summary>Info: no project was given, so the SBOM lists the product only (no installed files).</summary>
    public const string SbomNoFileList = "INS6302";

    /// <summary>Warning: a <c>.deps.json</c> file could not be read; its libraries are not in the SBOM.</summary>
    public const string SbomDepsUnreadable = "INS6303";

    /// <summary>Warning: <c>SOURCE_DATE_EPOCH</c> is not a valid number of seconds and was ignored.</summary>
    public const string SbomInvalidSourceDateEpoch = "INS6304";

    /// <summary>Warning: the MSI could not be copied into the PSADT <c>Files</c> folder.</summary>
    public const string PsadtMsiCopyFailed = "INS6310";

    /// <summary>Info: a secret property is not part of the PSADT msi arguments and must be supplied by the admin.</summary>
    public const string PsadtSecretProperty = "INS6311";

    /// <summary>Info: a secret property is left empty in the answer file.</summary>
    public const string AnswersSecretProperty = "INS6320";

    /// <summary>Warning: an ADMX policy writes outside the Group Policy keys, so the value stays after the policy is removed.</summary>
    public const string AdmxKeyOutsidePolicies = "INS6330";

    /// <summary>Info: the PDF deployment guide was not written because the text has characters the standard PDF fonts cannot show.</summary>
    public const string GuidePdfUnsupportedText = "INS6340";
}
