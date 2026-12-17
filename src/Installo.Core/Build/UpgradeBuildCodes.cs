namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the upgrade settings: <c>upgrade.replace</c> (INS3260 to INS3263) and the install folder of the previous version (INS3264).</summary>
public static class UpgradeBuildCodes
{
    /// <summary>Warning: <c>upgrade.replace: changed</c> with a fixed <c>product.productCode</c> (no major upgrade is built), so it is ignored.</summary>
    public const string ReplaceFixedProductCode = "INS3260";
    /// <summary>Error: <c>upgrade.replace: changed</c> together with <c>upgrade.allowDowngrade</c>.</summary>
    public const string ReplaceAllowDowngrade = "INS3261";
    /// <summary>Error: <c>upgrade.replace: changed</c> with an uninstall script that has <c>duringUpgrade</c>.</summary>
    public const string ReplaceScriptDuringUpgrade = "INS3262";
    /// <summary>Error: <c>upgrade.replace: changed</c> with instrumentation that has <c>duringUpgrade</c>.</summary>
    public const string ReplaceInstrumentationDuringUpgrade = "INS3263";
    /// <summary>Warning: the native custom action DLL was not found, so an upgrade does not propose the folder of the previous version in classic dialogs and silent installs.</summary>
    public const string InheritInstallDirDllMissing = "INS3264";
}
