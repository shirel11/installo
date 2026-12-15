namespace Installo.Core.Model;

/// <summary>Which installer UI the package shows during a full-UI install.</summary>
public enum UiStyle
{
    /// <summary>Embedded modern UI (Direct2D), falling back to the classic dialogs if it cannot load.</summary>
    Modern,
    /// <summary>Classic Windows Installer dialogs only.</summary>
    Classic,
    /// <summary>No dialogs: a basic progress bar only (still supports /qn).</summary>
    None,
}

/// <summary>Installer UI settings (YAML <c>ui:</c>).</summary>
/// <param name="Style">Which UI to show.</param>
/// <param name="Logo">PNG shown by the modern UI, relative to the YAML file.</param>
/// <param name="LaunchAfterInstall">Installed file (relative to INSTALLDIR) offered as "Launch now" on the finish page.</param>
/// <param name="Screens">Edits of the standard screens (YAML <c>ui.screens</c>) in canonical screen order, or null.</param>
public sealed record UiSpec(UiStyle Style = UiStyle.Modern, string? Logo = null, string? LaunchAfterInstall = null, IReadOnlyList<ScreenSpec>? Screens = null)
{
    /// <summary>Modern UI with no logo and no launch option.</summary>
    public static UiSpec Default { get; } = new();

    /// <summary>Accent color of the modern installer screens as <c>#RRGGBB</c> (YAML <c>ui.accent</c>), or null to follow the Windows accent color. The bundle window uses it too when <c>bundle.accent</c> is not set.</summary>
    public string? Accent { get; init; }

    /// <summary>Languages of the installer UI (YAML <c>ui.languages</c>) as culture names, the first is the default; null when only the product language is used.</summary>
    public IReadOnlyList<string>? Languages { get; init; }

    /// <summary>Project texts (YAML <c>ui.strings</c>): culture name to (string key to text); null when there are none.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Strings { get; init; }
}
