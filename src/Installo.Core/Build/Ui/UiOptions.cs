namespace Installo.Core.Build.Ui;

/// <summary>Options for the native MSI dialog set written by <see cref="UiTablesWriter"/>.</summary>
/// <param name="ProductName">Product name. Used only when the <c>Property</c> table has no <c>ProductName</c> row yet; dialogs always show <c>[ProductName]</c>.</param>
/// <param name="BannerBitmapPath">A 493x58 BMP for the banner of inner pages. When null a clean default is generated.</param>
/// <param name="DialogBitmapPath">A 493x312 BMP for the welcome and finish pages. When null a clean default is generated.</param>
/// <param name="LicenseRtfPath">RTF license text. When null the license dialog is skipped.</param>
/// <param name="ShowInstallDirDialog">Include the install folder dialog.</param>
/// <param name="ShowFeatureDialog">
/// Include the feature selection dialog (and the Change option of the maintenance dialog).
/// The caller passes true only when the package has more than one feature.
/// </param>
/// <param name="Language">
/// Language LCID of the dialog text (1033 English, 1037 Hebrew; see <see cref="UiLanguages.Supported"/>).
/// The database codepage must be able to hold the text: use 1255 for Hebrew.
/// </param>
/// <param name="FontFace">Font face used by all text styles.</param>
/// <param name="ProductIconPath">Optional .ico file stored in the <c>Icon</c> table and used as <c>ARPPRODUCTICON</c> when none is set.</param>
/// <param name="InstallDirProperty">Property that holds the install folder (edited by the install folder dialog).</param>
/// <param name="LaunchTarget">Formatted command line of the "Launch now" action, for example <c>"[#MyApp.exe]"</c>. When set the launch action runs it with the install folder as working directory (formatted at run time); null keeps the generic action that runs the path held by <c>INSTALLO_LAUNCH_TARGET</c>.</param>
/// <param name="Pages">Custom wizard pages (YAML <c>pages:</c>). Each becomes a dialog between the install folder or feature dialog and the ready dialog, shown for new installs only.</param>
public sealed record UiOptions(
    string ProductName,
    string? BannerBitmapPath = null,
    string? DialogBitmapPath = null,
    string? LicenseRtfPath = null,
    bool ShowInstallDirDialog = true,
    bool ShowFeatureDialog = true,
    int Language = 1033,
    string FontFace = "Segoe UI",
    string? ProductIconPath = null,
    string InstallDirProperty = "INSTALLDIR",
    string? LaunchTarget = null,
    IReadOnlyList<Installo.Core.Model.PageSpec>? Pages = null);
