namespace Installo.Core.Patching;

/// <summary>Diagnostic codes produced by patch preflight, creation and validation (INS6200 to INS6299).</summary>
public static class PatchCodes
{
    /// <summary>The baseline and target have different ProductCodes.</summary>
    public const string ProductCodeDiffers = "INS6201";
    /// <summary>The baseline and target have different UpgradeCodes.</summary>
    public const string UpgradeCodeDiffers = "INS6202";
    /// <summary>The target version is not higher than the baseline in the first three fields.</summary>
    public const string VersionNotIncreased = "INS6203";
    /// <summary>A component of the baseline is missing from the target.</summary>
    public const string ComponentRemoved = "INS6204";
    /// <summary>A component has a different key path in the target.</summary>
    public const string KeyPathChanged = "INS6205";
    /// <summary>A file belongs to another component in the target.</summary>
    public const string FileMoved = "INS6206";
    /// <summary>A new file has a sequence number that is not after all baseline files.</summary>
    public const string NewFileSequence = "INS6207";
    /// <summary>An existing file has a different sequence number in the target.</summary>
    public const string ExistingFileSequence = "INS6208";
    /// <summary>The platform (summary Template) differs.</summary>
    public const string PlatformDiffers = "INS6209";
    /// <summary>PatchWiz.dll was not found.</summary>
    public const string PatchWizMissing = "INS6210";
    /// <summary>PatchWiz failed to create the patch.</summary>
    public const string PatchWizFailed = "INS6211";
    /// <summary>An MSI or MSP could not be read.</summary>
    public const string Unreadable = "INS6212";
    /// <summary>The target ProductCode was rewritten to the baseline ProductCode.</summary>
    public const string ProductCodeAligned = "INS6213";
    /// <summary>The offline validation (administrative image) failed.</summary>
    public const string ValidationFailed = "INS6220";
    /// <summary>The patched administrative image differs from an image of the target.</summary>
    public const string ValidationMismatch = "INS6221";
    /// <summary>The offline validation could not run on this machine.</summary>
    public const string ValidationUnavailable = "INS6222";
    /// <summary>The YAML <c>patch:</c> section is not valid (no baselines, bad family, sequence or classification).</summary>
    public const string InvalidPatchSection = "INS1385";
    /// <summary>The baselines of one patch have different ProductCodes while alignProductCode is on.</summary>
    public const string BaselinesDiffer = "INS6250";
}
