namespace Installo.Core.Lint;

/// <summary>Diagnostic codes produced by the upgrade guard (INS4xxx).</summary>
public static class UpgradeCodes
{
    /// <summary>The UpgradeCode changed.</summary>
    public const string UpgradeCodeChanged = "INS4001";
    /// <summary>The version did not increase in its first three fields.</summary>
    public const string VersionNotIncreased = "INS4002";
    /// <summary>Only the 4th version field changed.</summary>
    public const string RevisionOnlyChange = "INS4003";
    /// <summary>The ProductCode is the same although the version changed.</summary>
    public const string ProductCodeUnchanged = "INS4004";
    /// <summary>The PackageCode is the same although the content differs.</summary>
    public const string PackageCodeUnchanged = "INS4005";
    /// <summary>The platform (summary Template) changed.</summary>
    public const string PlatformChanged = "INS4006";
    /// <summary>The install scope changed.</summary>
    public const string ScopeChanged = "INS4007";
    /// <summary>A component GUID now has a different KeyPath.</summary>
    public const string ComponentKeyPathChanged = "INS4008";
    /// <summary>A component GUID now installs to a different directory.</summary>
    public const string ComponentDirectoryChanged = "INS4009";
    /// <summary>The same target file belongs to a component with a different GUID.</summary>
    public const string FileComponentGuidChanged = "INS4010";
    /// <summary>One component GUID is shared by two different components.</summary>
    public const string ComponentGuidShared = "INS4011";
    /// <summary>A file version went down.</summary>
    public const string FileVersionDecreased = "INS4012";
    /// <summary>A versioned file changed but kept its version.</summary>
    public const string FileChangedSameVersion = "INS4013";
    /// <summary>The default install directory changed.</summary>
    public const string InstallDirChanged = "INS4014";
    /// <summary>A feature was removed or renamed.</summary>
    public const string FeatureRemoved = "INS4015";
    /// <summary>A service was removed or renamed.</summary>
    public const string ServiceChanged = "INS4016";
    /// <summary>RemoveExistingProducts is missing.</summary>
    public const string RemoveExistingMissing = "INS4017";
    /// <summary>RemoveExistingProducts runs after InstallFinalize.</summary>
    public const string RemoveExistingTooLate = "INS4018";
    /// <summary>The MSI file name changed although the ProductCode is the same.</summary>
    public const string MsiFileNameChanged = "INS4142";
    /// <summary>A component was removed although the ProductCode is the same.</summary>
    public const string ComponentRemovedSameProduct = "INS4143";
    /// <summary>An MSI file could not be read.</summary>
    public const string Unreadable = "INS4099";
}
