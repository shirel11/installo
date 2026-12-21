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
/// <param name="Logo">Image shown by the modern UI (.png, .ico, .jpg, .jpeg or .bmp, converted to PNG at build time), relative to the YAML file.</param>
/// <param name="LaunchAfterInstall">Installed file (relative to INSTALLDIR) offered as "Launch now" on the finish page.</param>
/// <param name="Screens">Edits of the standard screens (YAML <c>ui.screens</c>) in canonical screen order, or null.</param>
public sealed record UiSpec(UiStyle Style = UiStyle.Modern, string? Logo = null, string? LaunchAfterInstall = null, IReadOnlyList<ScreenSpec>? Screens = null)
{
    /// <summary>Modern UI with no logo and no launch option.</summary>
    public static UiSpec Default { get; } = new();

    /// <summary>Whether the "launch" checkbox starts ticked (YAML <c>ui.launchAfterInstall.checked</c>, default true).</summary>
    public bool LaunchChecked { get; init; } = true;

    /// <summary>Own text of the "launch" checkbox (YAML <c>ui.launchAfterInstall.text</c>, may be a <c>${text:key}</c>), or null for "Launch &lt;product&gt;".</summary>
    public string? LaunchText { get; init; }

    /// <summary>Condition that shows the "launch" checkbox (YAML <c>ui.launchAfterInstall.when</c>; it may use the values of inputs on the finish screen), or null.</summary>
    public string? LaunchWhen { get; init; }

    /// <summary>True when the launch checkbox differs from the built-in one (not ticked, own text or a condition), so the modern UI needs the "launch" entry of <c>pages.json</c>.</summary>
    public bool LaunchCustomized => !string.IsNullOrWhiteSpace(LaunchAfterInstall) && (!LaunchChecked || !string.IsNullOrEmpty(LaunchText) || !string.IsNullOrEmpty(LaunchWhen));

    /// <summary>Accent color of the modern installer screens as <c>#RRGGBB</c> (YAML <c>ui.accent</c>), or null to follow the Windows accent color. The bundle window uses it too when <c>bundle.accent</c> is not set.</summary>
    public string? Accent { get; init; }

    /// <summary>Languages of the installer UI (YAML <c>ui.languages</c>) as culture names, the first is the default; null when only the product language is used.</summary>
    public IReadOnlyList<string>? Languages { get; init; }

    /// <summary>Project texts (YAML <c>ui.strings</c>): culture name to (string key to text); null when there are none.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>? Strings { get; init; }
}
