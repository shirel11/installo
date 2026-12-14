namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the fixed ProductCode and stable file sequence feature: INS2050 (ids), INS3140-INS3141 (builder), INS4140-INS4141 (planner lint); INS4142-INS4143 are in UpgradeCodes.</summary>
public static class MinorUpgradeCodes
{
    /// <summary>Error: <c>product.productCode</c> equals the UpgradeCode.</summary>
    public const string ProductCodeIsUpgradeCode = "INS2050";
    /// <summary>Warning: the baseline MSI could not be read, so File.Sequence numbers were not kept.</summary>
    public const string BaselineUnreadable = "INS3140";
    /// <summary>Info: File.Sequence numbers were kept from the baseline.</summary>
    public const string SequencesKept = "INS3141";
    /// <summary>Warning: a fixed ProductCode combined with settings that mean a new product per version.</summary>
    public const string FixedProductCodeConflict = "INS4140";
    /// <summary>Info: a fixed ProductCode but no baseline to keep File.Sequence numbers.</summary>
    public const string FixedProductCodeNoBaseline = "INS4141";

}
